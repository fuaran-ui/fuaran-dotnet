module Fuaran.UI.Tests.PageDocumentTests

// ============================================================================
//  Phase 2522 - the page document and its demanded projection.
//
//  A page document is a tree, a sidecar of requests its query sources name,
//  and provenance (WIRE_FORMAT §32). These tests pin its codec (byte-identical
//  round trips, the binding rule's two refusals), the demanded projection
//  (hand-stated answers, not the implementation's), the signed read-set
//  (sign, verify by recomputation, and each refusal named apart: no key, a
//  foreign key, drift with the excess named, a bad signature), the validator's
//  page-document mode (FUARAN166, FUARAN167), the per-source schema check, the
//  page rules on the apply path (Phase 2552), and the `page-document/` corpus family, which this suite emits with
//  `FUARAN_REGEN=1` and otherwise compares byte for byte.
// ============================================================================

open System
open System.IO
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types

// ─── authored cases ──────────────────────────────────────────────────────────

let private documentOf (tree: string) (requests: string) (provenance: string) : string =
    sprintf """{"kind":"pageDocument","version":1,"tree":%s,"requests":%s,"provenance":%s}""" tree requests provenance

/// A row cell, boxed: a value never null.
let private cell (v: 'T) : obj = Unchecked.nonNull (box v)

let private provenance =
    """{"author":"team-admin","at":"2026-10-30T09:00:00Z","opsHeads":{"platform":"sha256:0000000000000000000000000000000000000000000000000000000000000001"},"seededFrom":"sales/overview@1.0.0"}"""

let private presentationTree =
    """{"id":"page","kind":{"$type":"Box","children":[{"id":"revenue-today","kind":{"$type":"Metric","label":"Revenue today","value":{"$type":"Query","name":"revenue-today"}}},{"id":"revenue-trend","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Query","name":"revenue-by-store-30d","dependsOn":["range"]},"title":"Revenue by store","xField":"day","yFields":["revenue","orders"]}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""

let private presentationRequests =
    """{"revenue-today":{"kind":"presentation","payload":{"kind":"comparison","metrics":["revenue"],"period":{"day":"2026-10-30","rangeDays":1},"tableId":"sales.store"}},"revenue-by-store-30d":{"dependsOn":["range"],"kind":"presentation","payload":{"kind":"trend","metrics":["revenue","orders"],"period":{"day":"2026-10-30","rangeDays":30},"subjectLevel":"store","tableId":"sales.store"}}}"""

/// A stored analytics page: a metric and a chart, each on a presentation request.
let presentationPage = documentOf presentationTree presentationRequests provenance

/// Phase 2568 — the same page with the chart's series read from its rows: an
/// empty `yFields` over the trend request, whose columns the resolver names (one
/// per store). Only the tree's `yFields` differs from `presentationPage`.
let derivedSeriesPage =
    documentOf
        (presentationTree.Replace("\"yFields\":[\"revenue\",\"orders\"]", "\"yFields\":[]"))
        presentationRequests
        provenance

let private pipelineTree =
    """{"id":"analysis","kind":{"$type":"Box","children":[{"id":"basket","kind":{"$type":"DataGrid","columns":[{"field":"category","kind":{"$type":"Text"},"label":"Category"},{"field":"perShopper","kind":{"$type":"Text"},"label":"Per shopper"}],"rowKeyField":"category","source":{"$type":"Query","name":"basket-by-category"}}},{"id":"orders-spark","kind":{"$type":"Sparkline","source":{"$type":"Query","name":"orders-7d","dependsOn":["store"]}}},{"id":"lookup","kind":{"$type":"Metric","label":"Lookup","value":{"$type":"Query","name":"lookup"}}},{"id":"export","kind":{"$type":"Button","label":"Export","onClick":{"$type":"Invoke","args":[],"capabilityId":"export.csv"}}},{"id":"refresh","kind":{"$type":"Button","label":"Refresh","onClick":{"$type":"Call","endpoint":"/api/refresh"}}},{"id":"guest","kind":{"$type":"Mount","capabilities":["notify"],"channel":{"direction":"OutOnly"},"scopeId":"guest-panel"}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""

let private pipelineRequests =
    """{"basket-by-category":{"kind":"pipeline","payload":{"metrics":["revenue","shoppers"],"pipeline":[{"$type":"groupBy","aggs":[{"fn":"sum","name":"revenue","of":"revenue"},{"fn":"sum","name":"shoppers","of":"shoppers"}],"keys":["category"]},{"$type":"derive","expr":{"$type":"col","name":"revenue"},"name":"perShopper"}],"tableId":"sales.category"}},"lookup":{"kind":"host.lookup","payload":{"q":"anything the host reads"}},"orders-7d":{"dependsOn":["store"],"kind":"presentation","payload":{"metrics":["orders"],"subjectLevel":"store","tableId":"sales.store"}}}"""

/// A pipeline page: a grid on a pipeline request, a sparkline on a presentation
/// request, a metric on a request of a kind the language tier does not declare,
/// and the three discriminators that name reach (Invoke, Call, Mount).
let pipelinePage = documentOf pipelineTree pipelineRequests provenance

let private decodeOk (json: string) : PageDocument =
    match PageDocument.decode json with
    | Ok d -> d
    | Error r -> failtestf "authored page refused: %A" r

let private canonicalOf (json: string) : string = PageDocument.encode (decodeOk json)

let private demandedOf (doc: PageDocument) : DemandedPage =
    match DemandedPage.ofDocument doc with
    | Ok d -> d
    | Error r -> failtestf "demanded projection refused: %A" r

// ─── a test signer: a keyed digest, the shape of a real one ──────────────────

let private signatureOf (key: string) (head: string) : string = Hash.sha256Hex (key + "|" + head)

let private sinkFor (key: string) : IAttestationSink =
    { new IAttestationSink with
        member _.Sign head =
            Some
                { Head = head
                  KeyId = key
                  Signature = signatureOf key head }

        member _.Verify attestation head =
            attestation.Signature = signatureOf attestation.KeyId head }

let private crypto: Fuaran.Program.Bounded.ClaimVerifier<string> =
    { KeyId = id
      Verify = fun head signature key -> async { return signature = signatureOf key head } }

let private signOk (doc: PageDocument) : SignedPage =
    match SignedPage.sign (sinkFor "page-key") doc with
    | Ok s -> s
    | Error r -> failtestf "sign refused: %A" r

let private verify (key: string option) (doc: PageDocument) (signed: SignedPage) =
    SignedPage.verify crypto key doc signed |> Async.RunSynchronously

let private codesOf (defects: PreEmitValidate.PreEmitDefect list) : string list =
    defects
    |> List.map (fun d -> let code, _, _ = PreEmitValidate.describe d in code)

/// A page whose tree is `tree` and whose sidecar holds one presentation request
/// per key named.
let private pageWith (tree: string) (keys: string list) : string =
    let requests =
        keys
        |> List.map (fun k ->
            sprintf
                "\"%s\":{\"kind\":\"presentation\",\"payload\":{\"metrics\":[\"revenue\"],\"tableId\":\"sales.store\"}}"
                k)
        |> String.concat ","

    documentOf tree ("{" + requests + "}") provenance

let private chartInlineRows =
    """{"id":"inline-chart","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Static","value":[{"day":"Mon","revenue":10}]},"xField":"day","yFields":["revenue"]}}"""

/// Phase 2568 — an empty `yFields` over inline rows: the columns are the tree's
/// own, so the series are the author's to name.
let private chartDerivedInlineRows =
    """{"id":"inline-derived","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Static","value":[{"day":"Mon","north":10,"south":7}]},"xField":"day","yFields":[]}}"""

let private metricOnState =
    """{"id":"m","kind":{"$type":"Metric","label":"Total","value":{"$type":"State","key":"total"}}}"""

let private gridStaticRows =
    """{"id":"g","kind":{"$type":"DataGrid","columns":[{"field":"a","kind":{"$type":"Text"},"label":"A"}],"source":{"$type":"Static"},"staticRows":{"headers":["A"],"rows":[["1"]]}}}"""

// Phase 2552 - ops over the presentation page, as the wire writes them.
let private retitleChart =
    """{"$type":"UpdateProp","path":"Title","target":"revenue-trend","value":"Revenue"}"""

let private retitleInlineChart =
    """{"$type":"UpdateProp","path":"Title","target":"inline-chart","value":"Inline"}"""

let private insertInlineChart =
    """{"$type":"InsertChild","child":{"id":"inline-chart","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Static","value":[{"day":"Mon","revenue":10}]},"xField":"day","yFields":["revenue"]}},"parentId":"page"}"""

let private metricOnStatic =
    """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":5},"slot":"Value","target":"revenue-today"}"""

let private metricOnStateOp =
    """{"$type":"ReplaceBinding","binding":{"$type":"State","key":"total"},"slot":"Value","target":"revenue-today"}"""

let private removeMetric = """{"$type":"RemoveNode","target":"revenue-today"}"""

// Phase 3014 - a chart card stored as a page: a breakdown chart and a
// day-on-day comparison chart, and the three values the card states of their
// rows - the headline total, the legend, the change table - as projections.
// The comparison's two series are named by their data (the two dates), so the
// change table reads them by position.
let private projectionTree =
    """{"id":"card","kind":{"$type":"Box","children":[{"id":"headline","kind":{"$type":"Metric","label":"Revenue","value":{"$type":"Query","name":"headline-total"}}},{"id":"store-breakdown","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Query","name":"breakdown","dependsOn":["range"]},"title":"Revenue by store","xField":"subject","yFields":["revenue"]}},{"id":"store-comparison","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Query","name":"comparison","dependsOn":["range"]},"title":"Day on day","xField":"subject","yFields":[]}},{"id":"legend","kind":{"$type":"DataGrid","columns":[{"field":"subject","kind":{"$type":"Text"},"label":"Store"}],"rowKeyField":"subject","source":{"$type":"Query","name":"stores"}}},{"id":"changes","kind":{"$type":"DataGrid","columns":[{"field":"subject","kind":{"$type":"Text"},"label":"Store"},{"field":"change","kind":{"$type":"Text"},"label":"Change"}],"rowKeyField":"subject","source":{"$type":"Query","name":"change"}}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""

let private headlineTotal =
    """{"kind":"projection","payload":{"kind":"sum","node":"store-breakdown","of":{"field":"revenue"},"source":"breakdown"}}"""

let private projectionRequestsWith (headline: string) =
    """{"breakdown":{"dependsOn":["range"],"kind":"presentation","payload":{"kind":"breakdown","metrics":["revenue"],"period":{"day":"2026-10-30","rangeDays":1},"subjectLevel":"store","tableId":"sales.store"}},"change":{"kind":"projection","payload":{"from":{"series":0},"kind":"difference","node":"store-comparison","relative":true,"source":"comparison","to":{"series":1}}},"comparison":{"dependsOn":["range"],"kind":"presentation","payload":{"kind":"comparison","metrics":["revenue"],"period":{"day":"2026-10-30","rangeDays":2},"subjectLevel":"store","tableId":"sales.store"}},"headline-total":"""
    + headline
    + ""","stores":{"kind":"projection","payload":{"kind":"distinct","node":"store-comparison","of":{"field":"subject"},"source":"comparison"}}}"""

/// The card as a stored page: three projections over two presentation requests.
let projectionPage =
    documentOf projectionTree (projectionRequestsWith headlineTotal) provenance

/// The card page with its headline projection's payload replaced.
let private headlineAs (payload: string) =
    documentOf
        projectionTree
        (projectionRequestsWith (sprintf """{"kind":"projection","payload":%s}""" payload))
        provenance

/// The breakdown and comparison rows the card is drawn from, as a host resolves
/// them: (rows, the column order the source states). East has no figure for
/// the first day, and South's first day is zero.
let private breakdownRows: Row list * string list =
    [ Map.ofList [ "subject", cell "north"; "revenue", cell 120.0 ]
      Map.ofList [ "subject", cell "south"; "revenue", cell 5.0 ]
      Map.ofList [ "subject", cell "east"; "revenue", cell 42.5 ] ],
    [ "subject"; "revenue" ]

let private comparisonRows: Row list * string list =
    [ Map.ofList [ "subject", cell "north"; "2026-10-29", cell 100.0; "2026-10-30", cell 120.0 ]
      Map.ofList [ "subject", cell "south"; "2026-10-29", cell 0.0; "2026-10-30", cell 5.0 ]
      Map.ofList [ "subject", cell "east"; "2026-10-30", cell 42.5 ] ],
    [ "subject"; "2026-10-29"; "2026-10-30" ]

/// A result as a host stores it (Phase 3236): rows whose source states a column
/// order are a table's rows (`TableRows`), and rows that state none are a plain
/// row list.
let private stored ((rows, columns): Row list * string list) : obj =
    match columns with
    | [] -> cell rows
    | stated ->
        cell (
            Fuaran.UI.Renderer.BindingResolver.TableRows(
                stated |> List.map (fun c -> Fuaran.Core.Field.create c Fuaran.Core.FloatType),
                rows
            )
        )

/// The reading of a stored result and the pipeline evaluator every host passes:
/// the published ones (`Fuaran.UI.Renderer.Core`).
let private rowsOf = Fuaran.UI.Renderer.BindingResolver.resultRows
let private evalPipeline = Fuaran.UI.Renderer.BindingResolver.pagePipelineEvaluator

// ─── Phase 3368 — two whole cards as signed stored pages (Task 3) ────────────

module WholeCardPipelineFixture =

    open Fuaran.Compute

    let private gbp0 = CellFormat.Currency("GBP", Some 0, None)
    let private pct1 = CellFormat.Percent(Some 1, None)

    let boundText (queryName: string) : TextSource =
        TextSource.Bound(Binding.Query(queryName, unbox, None))

    let queryFloat (queryName: string) : Binding<float> = Binding.Query(queryName, unbox, None)

    let queryRows (queryName: string) : Binding<Row seq> = Binding.Query(queryName, unbox, None)

    let pipelineRequestJson (source: string) (output: string) (steps: Transform list) : JVal =
        JObj
            [ "kind", JStr "projection"
              "payload",
              JObj
                  [ "kind", JStr "pipeline"
                    "output", JStr output
                    "source", JStr source
                    "steps", JArr(steps |> List.map DataFrameCodec.encodeTransform) ] ]

    let presentationJson (kind: string) (subjectLevel: string) (dependsOn: string list) : JVal =
        JObj
            [ "dependsOn", JArr(dependsOn |> List.map JStr)
              "kind", JStr "presentation"
              "payload",
              JObj
                  [ "kind", JStr kind
                    "metrics", JArr [ JStr "revenue" ]
                    "subjectLevel", JStr subjectLevel
                    "tableId", JStr "sales.site" ] ]

    let gridColumn (field: string) (label: string) (fmt: CellFormat) : ColumnErased<obj> =
        { Defaults.columnErased with
            Field = Some field
            Format = fmt
            Label = label }

    let dataGridNode
        (id: string)
        (rowKeyField: string)
        (source: Binding<Row seq>)
        (columns: ColumnErased<obj> list)
        : Node<obj> =
        { (Fuaran.text id "") with
            Kind =
                NodeKind.DataGrid
                    { Defaults.dataGrid with
                        Columns = columns
                        RowKeyField = Some rowKeyField
                        Source = source } }

    /// Stored compared-breakdown card (1 chart, 1 presentation request, 6 pipeline projections).
    let comparedBreakdownStoredPageJson: string =
        let tree: Node<obj> =
            Fuaran.box
                "compared-breakdown-card"
                { Defaults.box with
                    Role = BoxRole.Section
                    Children =
                        [ Fuaran.heading
                              "compared-breakdown-title"
                              { Defaults.heading with
                                  Level = 2
                                  Text = TextSource.Literal "Revenue by store" }
                          Fuaran.metric
                              "compared-breakdown-headline"
                              { Defaults.metric with
                                  Label = boundText "headline-label"
                                  Value = queryFloat "headline-total"
                                  Format = gbp0
                                  Trend = Some(queryFloat "headline-change")
                                  TrendFormat = Some pct1
                                  Subtext = Some(boundText "headline-against") }
                          Fuaran.chart
                              "compared-breakdown-chart"
                              { Defaults.chart with
                                  Kind = ChartKind.Bar
                                  Source = Binding.Query("comparison", unbox, Some [ "day" ])
                                  XField = "subject"
                                  YFields = []
                                  Title = Some(TextSource.Literal "Store comparison") }
                          Fuaran.heading
                              "compared-breakdown-table-heading"
                              { Defaults.heading with
                                  Level = 4
                                  Text = boundText "changes-heading" }
                          dataGridNode
                              "compared-breakdown-changes"
                              "subject"
                              (queryRows "change-rows")
                              [ gridColumn "subject" "Store" CellFormat.None
                                gridColumn "before" "Previous" gbp0
                                gridColumn "day" "Selected" gbp0
                                gridColumn "change" "Change" pct1 ] ] }

        let posEq (p: int) = Binary(Eq, Col "position", Lit(Int p))

        let headlineTotalSteps =
            [ Filter(posEq 1)
              GroupBy(
                  [],
                  [ { Fn = Sum
                      Of = "value"
                      Name = "total"
                      Weight = None } ]
              ) ]

        let headlineChangeSteps =
            [ Derive("before", Case([ posEq 0, Col "value" ], Lit Null))
              Derive("day", Case([ posEq 1, Col "value" ], Lit Null))
              GroupBy(
                  [],
                  [ { Fn = Sum
                      Of = "before"
                      Name = "before"
                      Weight = None }
                    { Fn = Sum
                      Of = "day"
                      Name = "day"
                      Weight = None } ]
              )
              Filter(Binary(Ne, Col "before", Lit(Float 0.0)))
              Derive("change", Binary(Div, Binary(Sub, Col "day", Col "before"), Col "before"))
              Project [ "change", "change" ] ]

        let datedSeriesLabelSteps (pos: int) (prefix: string) =
            [ Filter(posEq pos)
              Limit(Slot.Lit 1, Slot.Lit 0)
              Derive("label", ApplyFn(Concat, [ Lit(Str prefix); Col "series" ]))
              Project [ "label", "label" ] ]

        let changesHeadingSteps =
            [ Derive("beforeDate", Case([ posEq 0, Col "series" ], Lit Null))
              Derive("dayDate", Case([ posEq 1, Col "series" ], Lit Null))
              GroupBy(
                  [],
                  [ { Fn = Max
                      Of = "beforeDate"
                      Name = "beforeDate"
                      Weight = None }
                    { Fn = Max
                      Of = "dayDate"
                      Name = "dayDate"
                      Weight = None } ]
              )
              Derive("heading", ApplyFn(Concat, [ Col "dayDate"; Lit(Str " against "); Col "beforeDate" ]))
              Project [ "heading", "heading" ] ]

        let changeRowsSteps =
            [ Derive("before", Case([ posEq 0, Col "value" ], Lit Null))
              Derive("day", Case([ posEq 1, Col "value" ], Lit Null))
              GroupBy(
                  [ "x" ],
                  [ { Fn = Max
                      Of = "before"
                      Name = "before"
                      Weight = None }
                    { Fn = Max
                      Of = "day"
                      Name = "day"
                      Weight = None } ]
              )
              Filter(Binary(And, Not(IsNull(Col "before")), Not(IsNull(Col "day"))))
              Derive(
                  "change",
                  Case(
                      [ Binary(Ne, Col "before", Lit(Float 0.0)),
                        Binary(Div, Binary(Sub, Col "day", Col "before"), Col "before") ],
                      Lit Null
                  )
              )
              Project [ "x", "subject"; "before", "before"; "day", "day"; "change", "change" ] ]

        let requests =
            JObj
                [ "change-rows", pipelineRequestJson "comparison" "table" changeRowsSteps
                  "changes-heading", pipelineRequestJson "comparison" "text" changesHeadingSteps
                  "comparison", presentationJson "comparison" "store" [ "day" ]
                  "headline-against", pipelineRequestJson "comparison" "text" (datedSeriesLabelSteps 0 "against ")
                  "headline-change", pipelineRequestJson "comparison" "number" headlineChangeSteps
                  "headline-label", pipelineRequestJson "comparison" "text" (datedSeriesLabelSteps 1 "Total, ")
                  "headline-total", pipelineRequestJson "comparison" "number" headlineTotalSteps ]

        let docJson =
            JObj
                [ "kind", JStr "pageDocument"
                  "provenance",
                  (match Canonical.read provenance with
                   | Ok p -> p
                   | Error e -> failwithf "%A" e)
                  "requests", requests
                  "tree", Generated.encodeNodeJson tree
                  "version", JInt 1 ]

        Canonical.write Rendering.CrossHost docJson

    /// Compiled twin of the compared-breakdown card, built directly from the day's resolved facts.
    let compiledComparedBreakdownCard ((rows, columns): Row list * string list) : Node<obj> * BindingSources =
        let series =
            match columns with
            | _ :: rest -> rest
            | [] -> failwith "expected stated columns on compiled comparison facts"

        let beforeDate, dayDate =
            match series with
            | [ b; d ] -> b, d
            | other -> failwithf "expected 2 comparison dates, got %A" other

        let num (row: Row) (col: string) =
            match Map.tryFind col row with
            | Some(:? float as f) -> Some f
            | _ -> None

        let beforeTotal =
            rows |> List.sumBy (fun r -> num r beforeDate |> Option.defaultValue 0.0)

        let dayTotal =
            rows |> List.sumBy (fun r -> num r dayDate |> Option.defaultValue 0.0)

        let totalChange =
            if beforeTotal = 0.0 then
                None
            else
                Some((dayTotal - beforeTotal) / beforeTotal)

        let changeRows: Row list =
            rows
            |> List.choose (fun r ->
                match Map.tryFind "subject" r, num r beforeDate, num r dayDate with
                | Some subj, Some b, Some d ->
                    let baseRow = Map.ofList [ "subject", subj; "before", cell b; "day", cell d ]

                    Some(
                        if b = 0.0 then
                            baseRow
                        else
                            Map.add "change" (cell ((d - b) / b)) baseRow
                    )
                | _ -> None)

        let tree: Node<obj> =
            Fuaran.box
                "compared-breakdown-card"
                { Defaults.box with
                    Role = BoxRole.Section
                    Children =
                        [ Fuaran.heading
                              "compared-breakdown-title"
                              { Defaults.heading with
                                  Level = 2
                                  Text = TextSource.Literal "Revenue by store" }
                          Fuaran.metric
                              "compared-breakdown-headline"
                              { Defaults.metric with
                                  Label = TextSource.Literal("Total, " + dayDate)
                                  Value = Binding.Static(Some dayTotal)
                                  Format = gbp0
                                  Trend = Some(Binding.Static totalChange)
                                  TrendFormat = Some pct1
                                  Subtext = Some(TextSource.Literal("against " + beforeDate)) }
                          Fuaran.chart
                              "compared-breakdown-chart"
                              { Defaults.chart with
                                  Kind = ChartKind.Bar
                                  Source = Binding.Query("comparison", unbox, Some [ "day" ])
                                  XField = "subject"
                                  YFields = [ beforeDate; dayDate ]
                                  Title = Some(TextSource.Literal "Store comparison") }
                          Fuaran.heading
                              "compared-breakdown-table-heading"
                              { Defaults.heading with
                                  Level = 4
                                  Text = TextSource.Literal(dayDate + " against " + beforeDate) }
                          dataGridNode
                              "compared-breakdown-changes"
                              "subject"
                              (Binding.Static(Some(Seq.ofList changeRows)))
                              [ gridColumn "subject" "Store" CellFormat.None
                                gridColumn "before" "Previous" gbp0
                                gridColumn "day" "Selected" gbp0
                                gridColumn "change" "Change" pct1 ] ] }

        let sources =
            { BindingSources.empty with
                QueryResults = Map.ofList [ "comparison", stored (rows, columns) ] }

        tree, sources

    /// Stored trend card (1 chart, 1 presentation request, 6 pipeline projections).
    let trendStoredPageJson: string =
        let tree: Node<obj> =
            Fuaran.box
                "trend-card"
                { Defaults.box with
                    Role = BoxRole.Section
                    Children =
                        [ Fuaran.heading
                              "trend-title"
                              { Defaults.heading with
                                  Level = 2
                                  Text = TextSource.Literal "Daily revenue by site" }
                          Fuaran.metric
                              "trend-headline"
                              { Defaults.metric with
                                  Label = boundText "headline-label"
                                  Value = queryFloat "headline-total"
                                  Format = gbp0
                                  Trend = Some(queryFloat "headline-change")
                                  TrendFormat = Some pct1
                                  Subtext = Some(boundText "headline-against") }
                          Fuaran.heading
                              "trend-legend-heading"
                              { Defaults.heading with
                                  Level = 4
                                  Text = boundText "legend-heading" }
                          dataGridNode
                              "trend-legend"
                              "site"
                              (queryRows "legend-rows")
                              [ gridColumn "site" "Site" CellFormat.None; gridColumn "value" "Revenue" gbp0 ]
                          Fuaran.chart
                              "trend-chart"
                              { Defaults.chart with
                                  Kind = ChartKind.Line
                                  Source = Binding.Query("trend", unbox, Some [ "day"; "range" ])
                                  XField = "day"
                                  XScale = Some ChartXScale.Temporal
                                  YFields = []
                                  Title = Some(TextSource.Literal "Site trend") } ] }

        let lastDayWindow: WindowSpec =
            { PartitionBy = []
              OrderBy = [ "x", Desc ]
              Fn = CumulMax
              Of = "x"
              As = "lastDay" }

        let headlineTotalSteps =
            [ GroupBy(
                  [ "x" ],
                  [ { Fn = Sum
                      Of = "value"
                      Name = "total"
                      Weight = None } ]
              )
              Sort [ Slot.Lit "x", Desc ]
              Limit(Slot.Lit 1, Slot.Lit 0)
              Project [ "total", "total" ] ]

        let headlineLabelSteps (prefix: string) =
            [ Filter(Not(IsNull(Col "x")))
              GroupBy(
                  [],
                  [ { Fn = Max
                      Of = "x"
                      Name = "day"
                      Weight = None } ]
              )
              Filter(Not(IsNull(Col "day")))
              Derive("label", ApplyFn(Concat, [ Lit(Str prefix); Col "day" ]))
              Project [ "label", "label" ] ]

        let headlineChangeSteps =
            [ GroupBy(
                  [ "x" ],
                  [ { Fn = Sum
                      Of = "value"
                      Name = "total"
                      Weight = None } ]
              )
              Window lastDayWindow
              Derive("daysBack", ApplyFn(DateDiffDays, [ Col "x"; Col "lastDay" ]))
              Derive("now", Case([ Binary(Eq, Col "daysBack", Lit(Int 0)), Col "total" ], Lit Null))
              Derive("before", Case([ Binary(Eq, Col "daysBack", Lit(Int 7)), Col "total" ], Lit Null))
              GroupBy(
                  [],
                  [ { Fn = Sum
                      Of = "now"
                      Name = "now"
                      Weight = None }
                    { Fn = Count
                      Of = "before"
                      Name = "hasBefore"
                      Weight = None }
                    { Fn = Sum
                      Of = "before"
                      Name = "before"
                      Weight = None } ]
              )
              Filter(Binary(And, Binary(Gt, Col "hasBefore", Lit(Int 0)), Binary(Ne, Col "before", Lit(Float 0.0))))
              Derive("change", Binary(Div, Binary(Sub, Col "now", Col "before"), Col "before"))
              Project [ "change", "change" ] ]

        let headlineAgainstSteps =
            [ GroupBy(
                  [ "x" ],
                  [ { Fn = Count
                      Of = "value"
                      Name = "n"
                      Weight = None } ]
              )
              Window lastDayWindow
              Filter(Binary(Eq, ApplyFn(DateDiffDays, [ Col "x"; Col "lastDay" ]), Lit(Int 7)))
              Derive("label", ApplyFn(Concat, [ Lit(Str "against "); Col "x" ]))
              Project [ "label", "label" ]
              Limit(Slot.Lit 1, Slot.Lit 0) ]

        let legendRowsSteps =
            [ Window lastDayWindow
              Filter(Binary(And, Binary(Eq, Col "x", Col "lastDay"), Not(IsNull(Col "value"))))
              Sort [ Slot.Lit "position", Asc ]
              Project [ "series", "site"; "value", "value" ] ]

        let requests =
            JObj
                [ "headline-against", pipelineRequestJson "trend" "text" headlineAgainstSteps
                  "headline-change", pipelineRequestJson "trend" "number" headlineChangeSteps
                  "headline-label", pipelineRequestJson "trend" "text" (headlineLabelSteps "All sites, ")
                  "headline-total", pipelineRequestJson "trend" "number" headlineTotalSteps
                  "legend-heading", pipelineRequestJson "trend" "text" (headlineLabelSteps "On ")
                  "legend-rows", pipelineRequestJson "trend" "table" legendRowsSteps
                  "trend", presentationJson "trend" "site" [ "day"; "range" ] ]

        let docJson =
            JObj
                [ "kind", JStr "pageDocument"
                  "provenance",
                  (match Canonical.read provenance with
                   | Ok p -> p
                   | Error e -> failwithf "%A" e)
                  "requests", requests
                  "tree", Generated.encodeNodeJson tree
                  "version", JInt 1 ]

        Canonical.write Rendering.CrossHost docJson

    /// Compiled twin of the trend card, built directly from the day's resolved facts.
    let compiledTrendCard ((rows, columns): Row list * string list) : Node<obj> * BindingSources =
        let sites =
            match columns with
            | _ :: rest -> rest
            | [] -> failwith "expected stated columns on compiled trend facts"

        let num (row: Row) (col: string) =
            match Map.tryFind col row with
            | Some(:? float as f) -> Some f
            | _ -> None

        let lastRow = List.last rows
        let lastDay = string lastRow.["day"]

        let lastTotal =
            sites |> List.sumBy (fun s -> num lastRow s |> Option.defaultValue 0.0)

        let weekBeforeIso =
            DateTime
                .ParseExact(lastDay, "yyyy-MM-dd", Globalization.CultureInfo.InvariantCulture)
                .AddDays(-7.0)
                .ToString("yyyy-MM-dd", Globalization.CultureInfo.InvariantCulture)

        let beforeRow = rows |> List.tryFind (fun r -> string r.["day"] = weekBeforeIso)

        let change =
            beforeRow
            |> Option.bind (fun r ->
                let b = sites |> List.sumBy (fun s -> num r s |> Option.defaultValue 0.0)
                if b = 0.0 then None else Some((lastTotal - b) / b))

        let againstText =
            beforeRow
            |> Option.map (fun _ -> "against " + weekBeforeIso)
            |> Option.defaultValue ""

        let legendRows: Row list =
            sites
            |> List.choose (fun s ->
                num lastRow s
                |> Option.map (fun v -> Map.ofList [ "site", cell s; "value", cell v ]))

        let tree: Node<obj> =
            Fuaran.box
                "trend-card"
                { Defaults.box with
                    Role = BoxRole.Section
                    Children =
                        [ Fuaran.heading
                              "trend-title"
                              { Defaults.heading with
                                  Level = 2
                                  Text = TextSource.Literal "Daily revenue by site" }
                          Fuaran.metric
                              "trend-headline"
                              { Defaults.metric with
                                  Label = TextSource.Literal("All sites, " + lastDay)
                                  Value = Binding.Static(Some lastTotal)
                                  Format = gbp0
                                  Trend = Some(Binding.Static change)
                                  TrendFormat = Some pct1
                                  Subtext = Some(TextSource.Literal againstText) }
                          Fuaran.heading
                              "trend-legend-heading"
                              { Defaults.heading with
                                  Level = 4
                                  Text = TextSource.Literal("On " + lastDay) }
                          dataGridNode
                              "trend-legend"
                              "site"
                              (Binding.Static(Some(Seq.ofList legendRows)))
                              [ gridColumn "site" "Site" CellFormat.None; gridColumn "value" "Revenue" gbp0 ]
                          Fuaran.chart
                              "trend-chart"
                              { Defaults.chart with
                                  Kind = ChartKind.Line
                                  Source = Binding.Query("trend", unbox, Some [ "day"; "range" ])
                                  XField = "day"
                                  XScale = Some ChartXScale.Temporal
                                  YFields = sites
                                  Title = Some(TextSource.Literal "Site trend") } ] }

        let sources =
            { BindingSources.empty with
                QueryResults = Map.ofList [ "trend", stored (rows, columns) ] }

        tree, sources

    /// Minimal chartless KPI stored page reading a single `pipeline` projection
    /// (`figure`) over a `presentation` request (`facts`), used by corpus
    /// shape/rule vectors and chartless KPI tests.
    let chartlessPipelinePage (output: string) (steps: Transform list) : string =
        let tree: Node<obj> =
            if output = "text" then
                Fuaran.heading
                    "kpi-heading"
                    { Defaults.heading with
                        Level = 3
                        Text = boundText "figure" }
            else
                Fuaran.metric
                    "kpi-metric"
                    { Defaults.metric with
                        Label = TextSource.Literal "Revenue"
                        Value = queryFloat "figure"
                        Format = gbp0 }

        let requests =
            JObj
                [ "facts", presentationJson "breakdown" "store" [ "day" ]
                  "figure", pipelineRequestJson "facts" output steps ]

        let docJson =
            JObj
                [ "kind", JStr "pageDocument"
                  "provenance",
                  (match Canonical.read provenance with
                   | Ok p -> p
                   | Error e -> failwithf "%A" e)
                  "requests", requests
                  "tree", Generated.encodeNodeJson tree
                  "version", JInt 1 ]

        Canonical.write Rendering.CrossHost docJson

    let comparedDay1Facts: Row list * string list =
        [ Map.ofList [ "subject", cell "north"; "2024-09-08", cell 100.0; "2024-09-09", cell 120.0 ]
          Map.ofList [ "subject", cell "south"; "2024-09-08", cell 0.0; "2024-09-09", cell 30.0 ]
          Map.ofList [ "subject", cell "east"; "2024-09-09", cell 15.0 ] ],
        [ "subject"; "2024-09-08"; "2024-09-09" ]

    let comparedDay2Facts: Row list * string list =
        [ Map.ofList [ "subject", cell "north"; "2024-09-09", cell 120.0; "2024-09-10", cell 150.0 ]
          Map.ofList [ "subject", cell "south"; "2024-09-09", cell 30.0; "2024-09-10", cell 45.0 ]
          Map.ofList [ "subject", cell "east"; "2024-09-09", cell 15.0; "2024-09-10", cell 25.0 ]
          Map.ofList [ "subject", cell "west"; "2024-09-09", cell 35.0; "2024-09-10", cell 40.0 ] ],
        [ "subject"; "2024-09-09"; "2024-09-10" ]

    let trendDay1Facts: Row list * string list =
        [ Map.ofList
              [ "day", cell "2024-09-02"
                "north", cell 100.0
                "south", cell 50.0
                "east", cell 30.0 ]
          Map.ofList
              [ "day", cell "2024-09-05"
                "north", cell 110.0
                "south", cell 55.0
                "east", cell 35.0 ]
          Map.ofList
              [ "day", cell "2024-09-09"
                "north", cell 120.0
                "south", cell 60.0
                "east", cell 36.0 ] ],
        [ "day"; "north"; "south"; "east" ]

    let sumValueSteps: Transform list =
        [ GroupBy(
              [],
              [ { Fn = Sum
                  Of = "value"
                  Name = "total"
                  Weight = None } ]
          ) ]

    let disallowedJoinStep: JVal =
        DataFrameCodec.encodeTransform (Join(Ref "other", [ "x", "x" ], Inner))

    let disallowedUnionStep: JVal = DataFrameCodec.encodeTransform (Union(Ref "other"))

module DisclosureCardFixtures =

    open Fuaran.Compute

    let private gbp0 = CellFormat.Currency("GBP", Some 0, None)

    let queryBool (queryName: string) : Binding<bool> = Binding.Query(queryName, unbox, None)

    let notesRequestJson (source: string) (output: string) : JVal =
        JObj
            [ "kind", JStr "projection"
              "payload", JObj [ "kind", JStr "notes"; "output", JStr output; "source", JStr source ] ]

    let completeRequestJson (source: string) (negate: bool) : JVal =
        let fields =
            [ yield "kind", JStr "complete"
              if negate then
                  yield "negate", JBool true
              yield "source", JStr source ]

        JObj [ "kind", JStr "projection"; "payload", JObj fields ]

    let sumRequestJson (source: string) (nodeId: string) (field: string) : JVal =
        JObj
            [ "kind", JStr "projection"
              "payload",
              JObj
                  [ "kind", JStr "sum"
                    "node", JStr nodeId
                    "of", JObj [ "field", JStr field ]
                    "source", JStr source ] ]

    /// Stored breakdown card using `sum` + `pipeline` total, `complete` (`is-complete`,
    /// `is-incomplete`), and `notes` (`has-notes`, `notes-text` Callout, `notes-rows` DataGrid).
    let breakdownDisclosureStoredPageJson: string =
        let calloutNode: Node<obj> =
            { Fuaran.callout
                  "breakdown-notes-callout"
                  { Defaults.callout with
                      Body = WholeCardPipelineFixture.boundText "notes-text" } with
                Visible = Some(queryBool "has-notes") }

        let notesTableNode: Node<obj> =
            { WholeCardPipelineFixture.dataGridNode
                  "breakdown-notes-grid"
                  "note"
                  (WholeCardPipelineFixture.queryRows "notes-rows")
                  [ WholeCardPipelineFixture.gridColumn "note" "Note" CellFormat.None ] with
                Visible = Some(queryBool "is-incomplete") }

        let gatedSummaryMetric: Node<obj> =
            { Fuaran.metric
                  "breakdown-complete-summary"
                  { Defaults.metric with
                      Label = TextSource.Literal "Verified store total"
                      Value = WholeCardPipelineFixture.queryFloat "pipeline-total"
                      Format = gbp0 } with
                Visible = Some(queryBool "is-complete") }

        let tree: Node<obj> =
            Fuaran.box
                "breakdown-disclosure-card"
                { Defaults.box with
                    Role = BoxRole.Section
                    Children =
                        [ Fuaran.heading
                              "breakdown-title"
                              { Defaults.heading with
                                  Level = 2
                                  Text = TextSource.Literal "Store revenue breakdown" }
                          Fuaran.metric
                              "breakdown-sum-headline"
                              { Defaults.metric with
                                  Label = TextSource.Literal "Headline total"
                                  Value = WholeCardPipelineFixture.queryFloat "sum-total"
                                  Format = gbp0 }
                          gatedSummaryMetric
                          Fuaran.chart
                              "breakdown-chart"
                              { Defaults.chart with
                                  Kind = ChartKind.Bar
                                  Source = Binding.Query("breakdown", unbox, Some [ "day" ])
                                  XField = "subject"
                                  YFields = [ "revenue" ]
                                  Title = Some(TextSource.Literal "Revenue by store") }
                          calloutNode
                          notesTableNode ] }

        let requests =
            JObj
                [ "breakdown", WholeCardPipelineFixture.presentationJson "breakdown" "store" [ "day" ]
                  "has-notes", notesRequestJson "breakdown" "boolean"
                  "is-complete", completeRequestJson "breakdown" false
                  "is-incomplete", completeRequestJson "breakdown" true
                  "notes-rows", notesRequestJson "breakdown" "table"
                  "notes-text", notesRequestJson "breakdown" "text"
                  "pipeline-total",
                  WholeCardPipelineFixture.pipelineRequestJson
                      "breakdown"
                      "number"
                      WholeCardPipelineFixture.sumValueSteps
                  "sum-total", sumRequestJson "breakdown" "breakdown-chart" "revenue" ]

        let docJson =
            JObj
                [ "kind", JStr "pageDocument"
                  "provenance",
                  (match Canonical.read provenance with
                   | Ok p -> p
                   | Error e -> failwithf "%A" e)
                  "requests", requests
                  "tree", Generated.encodeNodeJson tree
                  "version", JInt 1 ]

        Canonical.write Rendering.CrossHost docJson

    let fullBreakdownFacts: Row list * string list =
        [ Map.ofList [ "subject", cell "north"; "revenue", cell 120.0 ]
          Map.ofList [ "subject", cell "east"; "revenue", cell 80.0 ]
          Map.ofList [ "subject", cell "south"; "revenue", cell 45.0 ] ],
        [ "subject"; "revenue" ]

    let partialBreakdownFacts: Row list * string list =
        [ Map.ofList [ "subject", cell "north"; "revenue", cell 120.0 ]
          Map.ofList [ "subject", cell "east"; "revenue", cell 80.0 ] ],
        [ "subject"; "revenue" ]

// ─── the corpus family ───────────────────────────────────────────────────────

/// The `page-document/` family (WIRE_FORMAT §32.7), computed by the reference.
module Vectors =

    let FamilyDir = "page-document"
    let FileName = "page-document-vectors.json"

    let private parse (text: string) : JVal =
        match Canonical.read text with
        | Ok v -> v
        | Error e -> failwithf "canonical text unreadable: %A" e

    let private accepts =
        [ "presentation-page", presentationPage
          "pipeline-page", pipelinePage
          "derived-series-page", derivedSeriesPage
          "projection-page", projectionPage
          "pipeline-projection-page", WholeCardPipelineFixture.comparedBreakdownStoredPageJson
          "trend-pipeline-projection-page", WholeCardPipelineFixture.trendStoredPageJson
          "disclosure-projection-page", DisclosureCardFixtures.breakdownDisclosureStoredPageJson ]

    /// Documents decode refuses: (id, input).
    let rejects =
        [ "dangling-request-key",
          pageWith
              """{"id":"m","kind":{"$type":"Metric","label":"Revenue","value":{"$type":"Query","name":"revenue-yesterday"}}}"""
              []
          "request-no-source-names",
          pageWith
              """{"id":"m","kind":{"$type":"Metric","label":"Revenue","value":{"$type":"Query","name":"revenue"}}}"""
              [ "revenue"; "orphan" ]
          "presentation-without-metrics",
          documentOf
              """{"id":"m","kind":{"$type":"Metric","label":"Revenue","value":{"$type":"Query","name":"revenue"}}}"""
              """{"revenue":{"kind":"presentation","payload":{"tableId":"sales.store"}}}"""
              provenance
          "undeclared-member",
          presentationPage.Substring(0, presentationPage.Length - 1)
          + ",\"signature\":\"x\"}"
          "wrong-version", presentationPage.Replace("\"version\":1", "\"version\":2")
          "projection-with-depends-on",
          documentOf
              projectionTree
              (projectionRequestsWith (
                  headlineTotal.Replace(
                      "{\"kind\":\"projection\"",
                      "{\"dependsOn\":[\"range\"],\"kind\":\"projection\""
                  )
              ))
              provenance
          "projection-unknown-kind",
          headlineAs """{"kind":"mean","node":"store-breakdown","of":{"field":"revenue"},"source":"breakdown"}"""
          "projection-undeclared-member",
          headlineAs
              """{"kind":"sum","label":"Total","node":"store-breakdown","of":{"field":"revenue"},"source":"breakdown"}"""
          "projection-operand-names-both",
          headlineAs
              """{"kind":"sum","node":"store-breakdown","of":{"field":"revenue","series":0},"source":"breakdown"}"""
          "projection-negative-series",
          headlineAs """{"kind":"sum","node":"store-breakdown","of":{"series":-1},"source":"breakdown"}"""
          "projection-relative-false",
          headlineAs
              """{"from":{"series":0},"kind":"difference","node":"store-breakdown","relative":false,"source":"breakdown","to":{"series":0}}"""
          "projection-without-source", headlineAs """{"kind":"sum","node":"store-breakdown","of":{"field":"revenue"}}"""
          "pipeline-projection-with-node",
          headlineAs
              """{"kind":"pipeline","node":"store-breakdown","output":"number","source":"breakdown","steps":[{"$type":"distinct"}]}"""
          "pipeline-projection-empty-steps",
          headlineAs """{"kind":"pipeline","output":"number","source":"breakdown","steps":[]}"""
          "pipeline-projection-unknown-output",
          headlineAs """{"kind":"pipeline","output":"scalar","source":"breakdown","steps":[{"$type":"distinct"}]}"""
          "pipeline-projection-without-steps",
          headlineAs """{"kind":"pipeline","output":"number","source":"breakdown"}"""
          "pipeline-projection-int64-step",
          headlineAs
              """{"kind":"pipeline","output":"table","source":"breakdown","steps":[{"$type":"derive","expr":{"$type":"cast","expr":{"$type":"col","name":"value"},"type":"int64"},"name":"big"}]}"""
          "notes-projection-with-node",
          headlineAs """{"kind":"notes","node":"store-breakdown","output":"text","source":"breakdown"}"""
          "notes-projection-unknown-output", headlineAs """{"kind":"notes","output":"number","source":"breakdown"}"""
          "complete-projection-with-node",
          headlineAs """{"kind":"complete","node":"store-breakdown","source":"breakdown"}"""
          "complete-projection-negate-false", headlineAs """{"kind":"complete","negate":false,"source":"breakdown"}""" ]

    /// Documents decode accepts and the page rules refuse: (id, input).
    let rules =
        let steps65 = String.concat "," (List.replicate 65 """{"$type":"distinct"}""")

        [ "chart-inline-rows", pageWith chartInlineRows []
          "metric-on-state", pageWith metricOnState []
          "grid-static-rows", pageWith gridStaticRows []
          "chart-derived-inline-rows", pageWith chartDerivedInlineRows []
          "projection-source-not-the-charts",
          headlineAs """{"kind":"sum","node":"store-breakdown","of":{"field":"revenue"},"source":"comparison"}"""
          "projection-node-not-a-chart",
          headlineAs """{"kind":"sum","node":"legend","of":{"field":"subject"},"source":"comparison"}"""
          "projection-over-a-projection",
          headlineAs """{"kind":"distinct","node":"changes","of":{"field":"subject"},"source":"change"}"""
          "projection-field-undeclared",
          headlineAs """{"kind":"sum","node":"store-breakdown","of":{"field":"orders"},"source":"breakdown"}"""
          "projection-series-past-the-declared",
          headlineAs """{"kind":"sum","node":"store-breakdown","of":{"series":1},"source":"breakdown"}"""
          "projection-sum-of-the-axis",
          headlineAs """{"kind":"sum","node":"store-breakdown","of":{"field":"subject"},"source":"breakdown"}"""
          "projection-difference-from-the-axis",
          headlineAs
              """{"from":{"field":"subject"},"kind":"difference","node":"store-breakdown","source":"breakdown","to":{"field":"region"}}"""
          "pipeline-projection-over-a-projection",
          headlineAs """{"kind":"pipeline","output":"table","source":"change","steps":[{"$type":"distinct"}]}"""
          "pipeline-projection-source-absent",
          documentOf
              """{"id":"m","kind":{"$type":"Metric","label":"Revenue","value":{"$type":"Query","name":"figure"}}}"""
              """{"figure":{"kind":"projection","payload":{"kind":"pipeline","output":"number","source":"missing","steps":[{"$type":"distinct"}]}}}"""
              provenance
          "pipeline-projection-disallowed-join",
          headlineAs (
              Canonical.write
                  Rendering.CrossHost
                  (JObj
                      [ "kind", JStr "pipeline"
                        "output", JStr "table"
                        "source", JStr "breakdown"
                        "steps", JArr [ WholeCardPipelineFixture.disallowedJoinStep ] ])
          )
          "pipeline-projection-disallowed-union",
          headlineAs (
              Canonical.write
                  Rendering.CrossHost
                  (JObj
                      [ "kind", JStr "pipeline"
                        "output", JStr "table"
                        "source", JStr "breakdown"
                        "steps", JArr [ WholeCardPipelineFixture.disallowedUnionStep ] ])
          )
          "pipeline-projection-exceeds-step-bound",
          headlineAs (sprintf """{"kind":"pipeline","output":"table","source":"breakdown","steps":[%s]}""" steps65)
          "notes-projection-over-a-projection", headlineAs """{"kind":"notes","output":"text","source":"change"}"""
          "notes-projection-source-absent",
          documentOf
              """{"id":"m","kind":{"$type":"Text","text":{"$type":"Bound","binding":{"$type":"Query","name":"notes-text"}}}}"""
              """{"notes-text":{"kind":"projection","payload":{"kind":"notes","output":"text","source":"missing"}}}"""
              provenance
          "complete-projection-over-a-projection", headlineAs """{"kind":"complete","source":"change"}"""
          "complete-projection-source-absent",
          documentOf
              """{"id":"m","kind":{"$type":"Text","text":"Total"},"visible":{"$type":"Query","name":"is-complete"}}"""
              """{"is-complete":{"kind":"projection","payload":{"kind":"complete","source":"missing"}}}"""
              provenance ]

    /// Phase 3014 / Phase 3368 / Phase 3369 - documents the page-document validator mode
    /// (`validatePage`) passes whole: (id, input). The card's charts re-resolve
    /// on `range` / `day`, state keys no Filters chip declares (WIRE_FORMAT 32.1).
    let validates =
        [ "depends-on-names-a-state-key", presentationPage
          "projection-page", projectionPage
          "pipeline-projection-page", WholeCardPipelineFixture.comparedBreakdownStoredPageJson
          "trend-pipeline-projection-page", WholeCardPipelineFixture.trendStoredPageJson
          "disclosure-projection-page", DisclosureCardFixtures.breakdownDisclosureStoredPageJson ]

    let private marksJson (marks: ChartAnnotation list) : JVal =
        let dummy =
            Fuaran.chart
                "m"
                { Defaults.chart with
                    Annotations = Some marks }

        match Generated.encodeNodeJson dummy with
        | JObj fields ->
            match List.tryFind (fst >> (=) "kind") fields with
            | Some(_, JObj kindFields) ->
                match List.tryFind (fst >> (=) "annotations") kindFields with
                | Some(_, arr) -> arr
                | None -> JArr []
            | _ -> JArr []
        | _ -> JArr []

    let private sourceJson ((rows, columns): Row list * string list) (account: SourceAccount) : JVal =
        let cellJson (v: obj) =
            match v with
            | :? string as t -> JStr t
            | :? float as f -> JFloat f
            | other -> failwithf "an authored cell the vector cannot carry: %A" other

        JObj
            [ yield "columns", JArr(columns |> List.map JStr)
              if not account.Complete then
                  yield "complete", JBool false
              if not (List.isEmpty account.Marks) then
                  yield "marks", marksJson account.Marks
              if not (List.isEmpty account.Notes) then
                  yield "notes", JArr(account.Notes |> List.map JStr)
              yield
                  "rows",
                  JArr(
                      rows
                      |> List.map (fun r -> JObj(r |> Map.toList |> List.map (fun (k, v) -> k, cellJson v)))
                  ) ]

    let private valueJson (v: obj) : JVal option =
        let cellJson (c: obj) =
            match c with
            | :? string as t -> JStr t
            | :? float as f -> JFloat f
            | :? int as i -> JInt i
            | :? bool as b -> JBool b
            | :? HostPrelude.DecimalCell as d -> JStr d.Text
            | other -> failwithf "a projected cell the vector cannot carry: %A" other

        match v with
        | :? Cell as c when c = Cell.Null -> None
        | :? float as f -> Some(JFloat f)
        | :? string as t -> Some(JStr t)
        | :? bool as b -> Some(JBool b)
        | :? (Row list) as rows ->
            Some(
                JArr(
                    rows
                    |> List.map (fun r -> JObj(r |> Map.toList |> List.map (fun (k, c) -> k, cellJson c)))
                )
            )
        | other -> failwithf "a projected value the vector cannot carry: %A" other

    let private outcomeJson (o: SourceOutcome) : JVal =
        match o with
        | Ok(key, v, _) ->
            match valueJson v with
            | Some jv -> JObj [ "key", JStr key; "value", jv ]
            | None -> JObj [ "key", JStr key ]
        | Error r -> JObj [ "key", JStr r.Source; "refused", JStr r.Reason ]

    let private plainSrc (key: string) (rows: Row list * string list) = key, rows, SourceAccount.complete

    /// Phase 3014 / Phase 3368 / Phase 3369 - a stored page's projections computed over
    /// resolved rows and disclosure accounts: (id, pageJson, sources by key).
    let projects: (string * string * (string * (Row list * string list) * SourceAccount) list) list =
        [ "the-card", projectionPage, [ plainSrc "breakdown" breakdownRows; plainSrc "comparison" comparisonRows ]
          "a-subject-twice",
          projectionPage,
          [ plainSrc
                "comparison"
                (fst comparisonRows
                 @ [ Map.ofList [ "subject", cell "north"; "2026-10-29", cell 80.0; "2026-10-30", cell 60.0 ] ],
                 snd comparisonRows) ]
          "series-in-the-stated-column-order",
          projectionPage,
          [ plainSrc "comparison" (fst comparisonRows, [ "subject"; "2026-10-30"; "2026-10-29" ]) ]
          "series-in-ordinal-order-when-no-columns-are-stated",
          projectionPage,
          [ plainSrc "comparison" (fst comparisonRows, []) ]
          "a-non-number-in-a-summed-column",
          projectionPage,
          [ plainSrc
                "breakdown"
                (fst breakdownRows
                 @ [ Map.ofList [ "subject", cell "west"; "revenue", cell "n/a" ] ],
                 []) ]
          "a-comparison-with-one-series",
          projectionPage,
          [ plainSrc "comparison" ([ Map.ofList [ "subject", cell "north"; "2026-10-30", cell 1.0 ] ], []) ]
          "pipeline-compared-breakdown-day-1",
          WholeCardPipelineFixture.comparedBreakdownStoredPageJson,
          [ plainSrc "comparison" WholeCardPipelineFixture.comparedDay1Facts ]
          "pipeline-compared-breakdown-day-2",
          WholeCardPipelineFixture.comparedBreakdownStoredPageJson,
          [ plainSrc "comparison" WholeCardPipelineFixture.comparedDay2Facts ]
          "pipeline-compared-breakdown-zero-prior-total",
          WholeCardPipelineFixture.comparedBreakdownStoredPageJson,
          [ plainSrc
                "comparison"
                ([ Map.ofList [ "subject", cell "north"; "2024-09-08", cell 0.0; "2024-09-09", cell 120.0 ]
                   Map.ofList [ "subject", cell "south"; "2024-09-08", cell 0.0; "2024-09-09", cell 30.0 ] ],
                 [ "subject"; "2024-09-08"; "2024-09-09" ]) ]
          "pipeline-trend-card-day-1",
          WholeCardPipelineFixture.trendStoredPageJson,
          [ plainSrc "trend" WholeCardPipelineFixture.trendDay1Facts ]
          "pipeline-trend-card-short-window",
          WholeCardPipelineFixture.trendStoredPageJson,
          [ plainSrc
                "trend"
                ([ Map.ofList [ "day", cell "2024-09-08"; "north", cell 110.0; "south", cell 55.0 ]
                   Map.ofList [ "day", cell "2024-09-09"; "north", cell 120.0; "south", cell 60.0 ] ],
                 [ "day"; "north"; "south" ]) ]
          "pipeline-number-wrong-shape",
          WholeCardPipelineFixture.chartlessPipelinePage
              "number"
              [ Fuaran.Compute.Transform.Project [ "x", "x"; "value", "value" ] ],
          [ plainSrc "facts" breakdownRows ]
          "pipeline-number-non-numeric-cell",
          WholeCardPipelineFixture.chartlessPipelinePage
              "number"
              [ Fuaran.Compute.Transform.Limit(Fuaran.Compute.Slot.Lit 1, Fuaran.Compute.Slot.Lit 0)
                Fuaran.Compute.Transform.Project [ "x", "x" ] ],
          [ plainSrc "facts" breakdownRows ]
          "pipeline-text-non-text-cell",
          WholeCardPipelineFixture.chartlessPipelinePage
              "text"
              [ Fuaran.Compute.Transform.Limit(Fuaran.Compute.Slot.Lit 1, Fuaran.Compute.Slot.Lit 0)
                Fuaran.Compute.Transform.Project [ "value", "value" ] ],
          [ plainSrc "facts" breakdownRows ]
          "answer-with-none-of-marks-notes-or-incomplete",
          DisclosureCardFixtures.breakdownDisclosureStoredPageJson,
          [ plainSrc "breakdown" DisclosureCardFixtures.fullBreakdownFacts ]
          "answer-incomplete-with-notes",
          DisclosureCardFixtures.breakdownDisclosureStoredPageJson,
          [ "breakdown",
            DisclosureCardFixtures.partialBreakdownFacts,
            { Complete = false
              Marks = []
              Notes = [ "South store withheld (fewer than 5 transactions)" ] } ]
          "answer-complete-with-notes",
          DisclosureCardFixtures.breakdownDisclosureStoredPageJson,
          [ "breakdown",
            DisclosureCardFixtures.fullBreakdownFacts,
            { Complete = true
              Marks = []
              Notes = [ "East store figure is provisional"; "Audit closes Friday" ] } ]
          "answer-with-marks",
          WholeCardPipelineFixture.trendStoredPageJson,
          [ "trend",
            WholeCardPipelineFixture.trendDay1Facts,
            { Complete = true
              Marks =
                [ ChartAnnotation.EventMarker(
                      ChartAnnotationX.Date "2024-09-06",
                      Some(TextSource.Literal "Day not drawn")
                  ) ]
              Notes = [] } ]
          "answer-incomplete-non-number-still-refuses",
          DisclosureCardFixtures.breakdownDisclosureStoredPageJson,
          [ "breakdown",
            (fst DisclosureCardFixtures.partialBreakdownFacts
             @ [ Map.ofList [ "subject", cell "west"; "revenue", cell "n/a" ] ],
             snd DisclosureCardFixtures.partialBreakdownFacts),
            { Complete = false
              Marks = []
              Notes = [ "South store withheld" ] } ] ]

    /// Phase 2552 - op lists applied to the presentation page through the
    /// page-aware apply (`Apply.PageDocument.applyOps`) that it admits: (id, ops).
    let applyAccepts = [ "retitle-the-chart", [ retitleChart ] ]

    /// Op lists the page-aware apply refuses, over the presentation page unless a
    /// base is named: (id, base, ops).
    let applyRejects =
        [ "insert-chart-with-inline-rows", presentationPage, [ insertInlineChart ]
          "metric-on-static-source", presentationPage, [ metricOnStatic ]
          "metric-on-state", presentationPage, [ metricOnStateOp ]
          "remove-node-leaves-request-unnamed", presentationPage, [ removeMetric ]
          "second-op-breaks-a-rule", presentationPage, [ retitleChart; insertInlineChart ]
          "engine-refuses-the-op", presentationPage, [ """{"$type":"RemoveNode","target":"nope"}""" ]
          "page-already-broken", pageWith chartInlineRows [], [ retitleInlineChart ] ]

    let private breachJson (b: Fuaran.UI.Ops.Apply.PageRuleBreach) : JVal =
        JObj
            [ yield "code", JStr(Fuaran.UI.Ops.Apply.PageRule.name b.Rule)
              match b.Key with
              | Some k -> yield "key", JStr k
              | None -> ()
              match b.NodeId with
              | Some n -> yield "nodeId", JStr n
              | None -> ()
              match b.Slot with
              | Some s -> yield "slot", JStr s
              | None -> () ]

    let private applyRefusalJson (r: Fuaran.UI.Ops.Apply.PageApplyRefusal) : JVal =
        match r with
        | Fuaran.UI.Ops.Apply.PageApplyRefusal.PageInvalid bs ->
            JObj [ "refusal", JStr "PageInvalid"; "breaches", JArr(bs |> List.map breachJson) ]
        | Fuaran.UI.Ops.Apply.PageApplyRefusal.OpRefused(index, e) ->
            JObj
                [ "refusal", JStr "OpRefused"
                  "index", JInt index
                  "code", JStr(Fuaran.UI.Ops.Types.ApplyErrorCode.name e.Code) ]
        | Fuaran.UI.Ops.Apply.PageApplyRefusal.RulesBroken(index, bs) ->
            JObj
                [ "refusal", JStr "RulesBroken"
                  "index", JInt index
                  "breaches", JArr(bs |> List.map breachJson) ]

    let private opsOf (ops: string list) : Fuaran.UI.Ops.Types.TreeOp<obj> list =
        ops
        |> List.map (fun json ->
            match Fuaran.UI.Ops.JsonDecode.decodeOp json with
            | Ok op -> op
            | Error e -> failwithf "authored op refused: %A" e)

    let private refusalJson (r: PageRefusal) : JVal =
        match r with
        | PageRefusal.Malformed e ->
            JObj
                [ "refusal", JStr "Malformed"
                  "code", JStr(DecodeError.codeName e.Code)
                  "path", JStr(DecodePath.render e.Path) ]
        | PageRefusal.Unbound defects ->
            JObj
                [ "refusal", JStr "Unbound"
                  "defects",
                  JArr(
                      defects
                      |> List.map (fun d ->
                          match d with
                          | PageDocumentDefect.DanglingRequestKey(nodeId, key) ->
                              JObj [ "defect", JStr "DanglingRequestKey"; "nodeId", JStr nodeId; "key", JStr key ]
                          | PageDocumentDefect.UnnamedRequest key ->
                              JObj [ "defect", JStr "UnnamedRequest"; "key", JStr key ])
                  ) ]

    let private ruleJson (d: PreEmitValidate.PreEmitDefect) : JVal =
        let code, _, _ = PreEmitValidate.describe d

        match d with
        | PreEmitValidate.PreEmitDefect.PageSourceNotRequest(nodeId, _, slot, _)
        | PreEmitValidate.PreEmitDefect.PageInlineRows(nodeId, _, slot) ->
            JObj [ "code", JStr code; "nodeId", JStr nodeId; "slot", JStr slot ]
        | PreEmitValidate.PreEmitDefect.ProjectionSourceUnbound(key, nodeId, source) ->
            JObj
                [ "code", JStr code
                  "key", JStr key
                  "nodeId", JStr nodeId
                  "source", JStr source ]
        | PreEmitValidate.PreEmitDefect.ProjectionFieldUndeclared(key, nodeId, field)
        | PreEmitValidate.PreEmitDefect.ProjectionFieldNotNumeric(key, nodeId, field, _) ->
            JObj
                [ "code", JStr code
                  "key", JStr key
                  "nodeId", JStr nodeId
                  "field", JStr field ]
        | PreEmitValidate.PreEmitDefect.ProjectionPipelineSourceInvalid(key, source) ->
            JObj [ "code", JStr code; "key", JStr key; "source", JStr source ]
        | PreEmitValidate.PreEmitDefect.ProjectionPipelineVerbDisallowed(key, verb) ->
            JObj [ "code", JStr code; "key", JStr key; "verb", JStr verb ]
        | PreEmitValidate.PreEmitDefect.ProjectionPipelineBoundExceeded(key, steps, maxSteps) ->
            JObj
                [ "code", JStr code
                  "key", JStr key
                  "maxSteps", JInt maxSteps
                  "steps", JInt steps ]
        | PreEmitValidate.PreEmitDefect.ProjectionAccountSourceInvalid(key, kind, source) ->
            JObj [ "code", JStr code; "key", JStr key; "kind", JStr kind; "source", JStr source ]
        | other -> failwithf "a page rule vector raised a defect outside the page rules: %A" other

    /// The drift vector: the presentation page signed, then a request and a
    /// metric reading a table its read-set never named added to it.
    let driftedPage =
        presentationPage
            .Replace(
                "\"revenue-today\":{",
                "\"basket\":{\"kind\":\"presentation\",\"payload\":{\"metrics\":[\"shoppers\"],\"tableId\":\"sales.category\"}},\"revenue-today\":{"
            )
            .Replace(
                "\"children\":[",
                "\"children\":[{\"id\":\"basket\",\"kind\":{\"$type\":\"Metric\",\"label\":\"Shoppers\",\"value\":{\"$type\":\"Query\",\"name\":\"basket\"}}},"
            )

    let private description =
        "The page document (WIRE_FORMAT.md 32, Phase 2522). SELF-ENUMERATED (27.7): page-document/manifest.json names this file, so the directory is one corpus family, page-document. Emitted by the reference host (fuaran-dotnet: FUARAN_REGEN=1 over Fuaran.UI.Tests); the inputs are authored there and every answer is the reference's. accept: decode canonical with the host's page-document codec and re-encode it; the bytes must be equal (32.2). demanded is the canonical demanded document the host derives from it (32.4), treeHash and requestsHash its two content addresses and preimage the bytes a signature covers (32.5), each compared byte for byte. reject: decode input; the host must refuse it with expected (32.3: Malformed with the decode code and path, or Unbound with every defect in order). rules: decode input (it is accepted), run the page rules (32.6) and then the projection rules (32.10) and compare their findings with expectedDefects - a page rule as {code, nodeId, slot} in walk order, then a projection rule as {code, key, nodeId, source}, {code, key, nodeId, field}, {code, key, source}, {code, key, verb} or {code, key, maxSteps, steps} by projection key and, within one, in the order its columns or steps are written. validate (Phase 3014): decode input and run the whole page-document validator mode, the ordinary walk included (32.6); it must find nothing - a source's dependsOn naming a state key is a page parameter there, not a dangling filter. project (Phase 3014, Phase 3368): decode document, store each of sources (its rows, and the column order the source states) as that request's resolved result, and compute the page's projections over them (32.10); expected lists, by projection key, the value or the refusal of every projection whose source resolved - a sum or a pipeline number a number, a pipeline text a string, a distinct, a difference or a pipeline table an array of rows, and an empty scalar pipeline answer {key} with value omitted. A host compares each key, value and the fact of a refusal; the refusal's text is the reference's wording. drift: verify document against a read-set signed over signedDemanded; the host must refuse it as drift, its excess and shortfall the canonical demanded documents given (32.5). applyAccept: apply ops in order to document through the host's page-aware apply; the result must be expected, byte for byte (32.9). applyReject: the same apply must refuse with expected - PageInvalid with every breach, OpRefused with the op's index and the apply engine's code, or RulesBroken with the op's index and every breach, each breach {code, key?, nodeId?, slot?} with the page rules in walk order and then the binding rule - and leave the document unchanged (32.9)."

    /// The whole family file, as the reference computes it.
    let emit () : string =
        let accept =
            accepts
            |> List.map (fun (id, json) ->
                let doc = decodeOk json
                let demanded = DemandedPage.encode (demandedOf doc)
                let treeHash = PageDocument.treeHash doc
                let requestsHash = PageDocument.requestsHash doc

                JObj
                    [ "id", JStr id
                      "canonical", JStr(PageDocument.encode doc)
                      "demanded", JStr demanded
                      "treeHash", JStr treeHash
                      "requestsHash", JStr requestsHash
                      "preimage", JStr(SignedPage.preimage treeHash requestsHash demanded) ])

        let reject =
            rejects
            |> List.map (fun (id, json) ->
                match PageDocument.decode json with
                | Ok _ -> failwithf "%s: the reference ACCEPTED a document the family says it refuses" id
                | Error r -> JObj [ "id", JStr id; "input", JStr json; "expected", refusalJson r ])

        let rule =
            rules
            |> List.map (fun (id, json) ->
                let doc = decodeOk json

                match PageDocument.ruleDefects doc with
                | [] -> failwithf "%s: the page rules ACCEPTED a document the family says they refuse" id
                | ds ->
                    JObj
                        [ "id", JStr id
                          "input", JStr(PageDocument.encode doc)
                          "expectedDefects", JArr(ds |> List.map ruleJson) ])

        let drift =
            let signed = signOk (decodeOk presentationPage)
            let doc = decodeOk driftedPage

            match verify (Some "page-key") doc signed with
            | Error(PageVerifyRefusal.Drift d) ->
                [ JObj
                      [ "id", JStr "request-added-after-signing"
                        "document", JStr(PageDocument.encode doc)
                        "signedDemanded", JStr signed.Demanded
                        "excess", JStr(DemandedPage.encode d.Excess)
                        "shortfall", JStr(DemandedPage.encode d.Shortfall) ] ]
            | other -> failwithf "the drift vector did not drift: %A" other

        let validate =
            validates
            |> List.map (fun (id, json) ->
                let doc = decodeOk json
                let keys = doc.Requests |> Map.toList |> List.map fst |> Set.ofList

                match PreEmitValidate.validatePage PreEmitValidate.ValidateOptions.defaults keys doc.Tree with
                | Error ds -> failwithf "%s: the validator mode REFUSED a page the family says it passes: %A" id ds
                | Ok() -> JObj [ "id", JStr id; "input", JStr(PageDocument.encode doc) ])

        let project =
            projects
            |> List.map (fun (id, pageJson, sources) ->
                let doc = decodeOk pageJson

                let results =
                    BindingSources.applyOutcomes
                        BindingSources.empty
                        (sources |> List.map (fun (k, rows, account) -> Ok(k, stored rows, account)))

                JObj
                    [ "id", JStr id
                      "document", JStr(PageDocument.encode doc)
                      "sources", JObj(sources |> List.map (fun (k, rows, account) -> k, sourceJson rows account))
                      "expected", JArr(PageDocument.project rowsOf evalPipeline doc results |> List.map outcomeJson) ])

        let opsJson (ops: string list) = JArr(ops |> List.map parse)

        let applyAccept =
            applyAccepts
            |> List.map (fun (id, ops) ->
                let doc = decodeOk presentationPage

                match Fuaran.UI.Ops.Apply.PageDocument.applyOps (opsOf ops) doc with
                | Error r -> failwithf "%s: the page-aware apply REFUSED ops the family says it admits: %A" id r
                | Ok applied ->
                    JObj
                        [ "id", JStr id
                          "document", JStr(PageDocument.encode doc)
                          "ops", opsJson ops
                          "expected", JStr(PageDocument.encode applied) ])

        let applyReject =
            applyRejects
            |> List.map (fun (id, json, ops) ->
                let doc = decodeOk json
                let before = PageDocument.encode doc

                match Fuaran.UI.Ops.Apply.PageDocument.applyOps (opsOf ops) doc with
                | Ok _ -> failwithf "%s: the page-aware apply ADMITTED ops the family says it refuses" id
                | Error r ->
                    if PageDocument.encode doc <> before then
                        failwithf "%s: the refused apply moved the document" id

                    JObj
                        [ "id", JStr id
                          "document", JStr before
                          "ops", opsJson ops
                          "expected", applyRefusalJson r ])

        let file =
            JObj
                [ "version", JInt 1
                  "description", JStr description
                  "accept", JArr accept
                  "reject", JArr reject
                  "rules", JArr rule
                  "validate", JArr validate
                  "project", JArr project
                  "drift", JArr drift
                  "applyAccept", JArr applyAccept
                  "applyReject", JArr applyReject ]

        Canonical.write Rendering.CrossHost file + "\n"

    let regenerating = Environment.GetEnvironmentVariable "FUARAN_REGEN" = "1"

    let manifest =
        Canonical.write
            Rendering.CrossHost
            (JObj
                [ "version", JInt 1
                  "description",
                  JStr
                      "The page document (WIRE_FORMAT.md 32, Phase 2522). SELF-ENUMERATED, so the directory is one corpus family (27.7): `page-document`. page-document-vectors.json carries accepted documents with their canonical bytes, demanded documents, content addresses and signing preimages (32.2, 32.4, 32.5), documents the codec refuses (32.3), documents the page and projection rules refuse (32.6, 32.10), documents the whole validator mode passes (32.6), projections computed over resolved rows (32.10), a read-set drift (32.5), and op lists the page-aware apply admits and refuses (32.9). A host that renders a page document runs every vector through its own codec and derivation and compares byte for byte; a host that renders none declares the family not applicable (32.8). Emitted by the reference host (fuaran-dotnet, FUARAN_REGEN=1 over Fuaran.UI.Tests)."
                  "files", JArr [ JStr FileName ] ])
        + "\n"

// ─── the signed-page attestation vectors (Phase 2570) ────────────────────────

/// `attestation/page-corpus.json` in the specification repository: pages signed
/// by the .NET ECDSA P-256 provider, beside the refusals any verifier — the BCL
/// arm here, WebCrypto in the browser — must name. ECDSA signatures are not
/// deterministic and the signing key is discarded, so the file cannot be
/// re-emitted byte for byte. The check is therefore SEMANTIC: the committed
/// file holds exactly the vectors below, each document is the reference's
/// canonical page, and the .NET provider gives every expected verdict.
/// `FUARAN_REGEN=1` re-signs under a fresh key only when that check fails.
module SignedPageVectors =

    open System.Security.Cryptography
    open Fuaran.UI.OpStream.Abstractions

    let FileName = "page-corpus.json"

    [<Literal>]
    let SignerKeyId = "page-key-2026"

    /// The .NET provider, as the published `ClaimVerifier` wraps it.
    let crypto: Fuaran.Program.Bounded.ClaimVerifier<KeyDirectoryEntry> =
        { KeyId = fun key -> key.KeyId
          Verify = fun payload signature key -> EcdsaP256.claimVerifier.VerifyClaim payload signature key }

    /// What the record a vector carries was signed over.
    type SignedOver =
        | Presentation
        | Pipeline
        | PresentationForged

    /// (id, document, record, offered key name, expected verdict). The key
    /// names: `signer` (the signing key's public half), `foreign` (the same
    /// public half under another key id), `impostor` (another P-256 key under
    /// the signer's id) and `other-curve` (a secp256k1 key under the signer's
    /// id — a curve the algorithm id does not name, which both arms refuse).
    let pages: (string * string * SignedOver * string option * string) list =
        [ "accept-presentation-page", presentationPage, Presentation, Some "signer", "Verified"
          "accept-pipeline-page", pipelinePage, Pipeline, Some "signer", "Verified"
          "refuse-no-key", presentationPage, Presentation, None, "NoKey"
          "refuse-foreign-key", presentationPage, Presentation, Some "foreign", "ForeignKey"
          "refuse-drift", Vectors.driftedPage, Presentation, Some "signer", "Drift"
          "refuse-tree-moved",
          presentationPage.Replace("Revenue by store", "Store revenue"),
          Presentation,
          Some "signer",
          "BadSignature"
          "refuse-forged-signature", presentationPage, PresentationForged, Some "signer", "BadSignature"
          "refuse-impostor-key", presentationPage, Presentation, Some "impostor", "BadSignature"
          "refuse-other-curve-key", presentationPage, Presentation, Some "other-curve", "BadSignature" ]

    /// The verdict's name: `Verified`, or the refusal's §32.5 name.
    let verdictOf (result: Result<VerifiedPage, PageVerifyRefusal>) : string =
        match result with
        | Ok _ -> "Verified"
        | Error refusal -> SignedPage.refusalName refusal

    let private description =
        "Signed pages (WIRE_FORMAT.md 32.5, Phase 2570) - the page document's signed read-set under ecdsa-p256-sha256-v1, read by name like the two other files here and outside manifest.json (26.7). keys: key directory entries, each with a local `name`; publicKeySpki is base64 DER SubjectPublicKeyInfo. pages: decode `document` with the page-document codec and `signed` with the signed-record codec, offer the key named by `key` (no `key` member: offer none), verify (32.5: recompute, then check the base64 IEEE P1363 r||s signature over the UTF-8 bytes of the recomputed preimage) and assert the verdict is `expect`: Verified, or the refusal's 32.5 name (NoKey, ForeignKey, Drift, BadSignature). The signer, foreign and impostor keys are on P-256; other-curve is a secp256k1 key under the signer's id, which a verifier refuses because the algorithm id names P-256. Signed by the reference host's .NET provider under a key that was then discarded, so the vectors are re-signed, not re-emitted: fuaran-dotnet checks them semantically, and FUARAN_REGEN=1 over Fuaran.UI.Tests re-signs only when that check fails. `coverage` records which host pipelines run the file."

    let private coverage =
        JObj
            [ "fuaran-dotnet (.NET)",
              JStr "covered - Fuaran.UI.Tests (PageDocumentTests) verifies every vector through EcdsaP256 on the BCL"
              "fuaran-dotnet (Fable, browser)",
              JStr
                  "covered - tests/fable-laws law 10 verifies every vector through UiWitness.ecdsaP256 under WebCrypto and byte-compares its verdict lines with the .NET run" ]

    let private sinkOf (key: ECDsa) : IAttestationSink =
        { new IAttestationSink with
            member _.Sign head =
                Some
                    { Head = head
                      KeyId = SignerKeyId
                      Signature =
                        Convert.ToBase64String(key.SignData(Text.Encoding.UTF8.GetBytes head, HashAlgorithmName.SHA256)) }

            member _.Verify _ _ = false }

    let private entryJson (name: string) (keyId: string) (spki: string) : JVal =
        JObj
            [ "algorithm", JStr AttestationAlgorithm.ecdsaP256Sha256V1
              "keyId", JStr keyId
              "name", JStr name
              "publicKeySpki", JStr spki ]

    /// Sign every vector under a fresh key and render the whole file.
    let emitFresh () : string =
        use signer = ECDsa.Create ECCurve.NamedCurves.nistP256
        use impostor = ECDsa.Create ECCurve.NamedCurves.nistP256
        use otherCurve = ECDsa.Create(ECCurve.CreateFromValue "1.3.132.0.10")

        let spki (k: ECDsa) =
            Convert.ToBase64String(k.ExportSubjectPublicKeyInfo())

        let signedOf (json: string) =
            match SignedPage.sign (sinkOf signer) (decodeOk json) with
            | Ok s -> s
            | Error r -> failwithf "the reference refused to sign a vector page: %A" r

        let presentation = signedOf presentationPage
        let pipeline = signedOf pipelinePage

        let forged =
            let bytes = Convert.FromBase64String presentation.Signature
            bytes.[bytes.Length - 1] <- bytes.[bytes.Length - 1] ^^^ 1uy

            { presentation with
                Signature = Convert.ToBase64String bytes }

        let keys =
            [ entryJson "signer" SignerKeyId (spki signer)
              entryJson "foreign" "another-page-key" (spki signer)
              entryJson "impostor" SignerKeyId (spki impostor)
              entryJson "other-curve" SignerKeyId (spki otherCurve) ]

        let pageJson (id, json, over, key: string option, expect) =
            let record =
                match over with
                | Presentation -> presentation
                | Pipeline -> pipeline
                | PresentationForged -> forged

            JObj(
                [ "document", JStr(PageDocument.encode (decodeOk json))
                  "expect", JStr expect
                  "id", JStr id ]
                @ (key |> Option.map (fun k -> "key", JStr k) |> Option.toList)
                @ [ "signed", JStr(SignedPage.encode record) ]
            )

        Canonical.write
            Rendering.CrossHost
            (JObj
                [ "coverage", coverage
                  "description", JStr description
                  "keys", JArr keys
                  "pages", JArr(pages |> List.map pageJson)
                  "version", JInt 1 ])
        + "\n"

    let private str (name: string) (fields: (string * JVal) list) : string option =
        fields
        |> List.tryPick (fun (k, v) ->
            match v with
            | JStr s when k = name -> Some s
            | _ -> None)

    let private parseKey (v: JVal) : string * KeyDirectoryEntry =
        match v with
        | JObj fields ->
            match str "name" fields, str "keyId" fields, str "algorithm" fields, str "publicKeySpki" fields with
            | Some name, Some keyId, Some algorithm, Some spki ->
                name,
                { KeyId = keyId
                  Algorithm = algorithm
                  PublicKeySpki = spki
                  NotBefore = None
                  Expires = None
                  RevokedFrom = None }
            | _ -> failwith "a key entry lacks a member"
        | _ -> failwith "a key entry is not an object"

    /// Every way the committed file differs from what it must say; empty when
    /// it holds exactly the vectors above and the .NET provider agrees with each.
    let problems (text: string) : string list =
        match Canonical.read text with
        | Error e -> [ sprintf "the file is not canonical JSON: %A" e ]
        | Ok(JObj fields) ->
            let memberOf name =
                fields |> List.tryPick (fun (k, v) -> if k = name then Some v else None)

            let keys =
                match memberOf "keys" with
                | Some(JArr ks) -> ks |> List.map parseKey |> Map.ofList
                | _ -> Map.empty

            match memberOf "pages" with
            | Some(JArr committed) when List.length committed = List.length pages ->
                List.zip pages committed
                |> List.collect (fun ((id, json, _, key, expect), v) ->
                    match v with
                    | JObj page ->
                        let carried = str "id" page, str "document" page, str "key" page, str "expect" page
                        let wanted = Some id, Some(PageDocument.encode (decodeOk json)), key, Some expect

                        if carried <> wanted then
                            [ sprintf "%s: the vector is not the reference's (id, document, key or expect)" id ]
                        else
                            match str "signed" page |> Option.map SignedPage.decode with
                            | Some(Ok signed) ->
                                let offered = key |> Option.bind (fun k -> Map.tryFind k keys)

                                let verdict =
                                    SignedPage.verify crypto offered (decodeOk json) signed
                                    |> Async.RunSynchronously
                                    |> verdictOf

                                if verdict = expect then
                                    []
                                else
                                    [ sprintf
                                          "%s: the .NET provider answers %s, the vector expects %s"
                                          id
                                          verdict
                                          expect ]
                            | _ -> [ sprintf "%s: the signed record does not decode" id ]
                    | _ -> [ sprintf "%s: the vector is not an object" id ])
            | _ -> [ "the file does not hold exactly the reference's pages" ]
        | Ok _ -> [ "the file is not an object" ]

// ─── the tests ───────────────────────────────────────────────────────────────

[<Tests>]
let codecTests =
    testList
        "Phase 2522 - the page document codec"
        [ test "each authored page round-trips byte-identically through its canonical form" {
              for json in [ presentationPage; pipelinePage ] do
                  let canonical = canonicalOf json
                  Expect.equal (canonicalOf canonical) canonical "decode . encode is the identity on canonical bytes"
                  Expect.isTrue (Canonical.isCanonical Rendering.CrossHost canonical) "the encoding is canonical"
          }

          test "a pipeline request casting to int64 is refused by name: the UI wire has no 64-bit integer" {
              let cast =
                  """{"$type":"cast","expr":{"$type":"col","name":"revenue"},"type":"int64"}"""

              let json =
                  documentOf
                      pipelineTree
                      (pipelineRequests.Replace("""{"$type":"col","name":"revenue"}""", cast))
                      provenance

              match PageDocument.decode json with
              | Ok _ -> failtest "a pipeline casting to int64 was read"
              | Error r ->
                  let text = sprintf "%A" r
                  Expect.stringContains text "int64" "the refusal names the type"
                  Expect.stringContains text "not a UI wire column type" "and says the wire has no such type"
          }

          test "a pipeline request whose data spells int64 is data, not a type" {
              let literal = """{"$type":"lit","cell":{"$type":"Str","value":"int64"}}"""

              let json =
                  documentOf
                      pipelineTree
                      (pipelineRequests.Replace("""{"$type":"col","name":"revenue"}""", literal))
                      provenance

              match PageDocument.decode json with
              | Ok _ -> ()
              | Error r ->
                  Expect.isFalse
                      ((sprintf "%A" r).Contains "not a UI wire column type")
                      (sprintf "a string literal reading int64 was refused as the type: %A" r)
          }

          test "a query naming no request is refused, naming the reader and the key" {
              let json = fst Vectors.rejects.[0], snd Vectors.rejects.[0]

              match PageDocument.decode (snd json) with
              | Error(PageRefusal.Unbound [ PageDocumentDefect.DanglingRequestKey("m", "revenue-yesterday") ]) -> ()
              | other -> failtestf "expected the dangling key, got %A" other
          }

          test "a request no query names is refused, naming the key" {
              match PageDocument.decode (snd Vectors.rejects.[1]) with
              | Error(PageRefusal.Unbound [ PageDocumentDefect.UnnamedRequest "orphan" ]) -> ()
              | other -> failtestf "expected the unnamed request, got %A" other
          }

          test "a declared kind's absent field is refused at its path" {
              match PageDocument.decode (snd Vectors.rejects.[2]) with
              | Error(PageRefusal.Malformed e) ->
                  Expect.equal e.Code DecodeCode.MissingField "the code"

                  Expect.equal
                      (DecodePath.render e.Path)
                      "$[\"requests\"][\"revenue\"][\"payload\"][\"metrics\"]"
                      "the path"
              | other -> failtestf "expected MissingField, got %A" other
          }

          test "an undeclared member and another version are refused" {
              match PageDocument.decode (snd Vectors.rejects.[3]) with
              | Error(PageRefusal.Malformed e) -> Expect.equal e.Code DecodeCode.UndeclaredMember "undeclared"
              | other -> failtestf "expected UndeclaredMember, got %A" other

              match PageDocument.decode (snd Vectors.rejects.[4]) with
              | Error(PageRefusal.Malformed e) -> Expect.equal e.Code DecodeCode.OutOfRange "version"
              | other -> failtestf "expected the version refusal, got %A" other
          }

          test "parameterDependents inverts the sidecar's dependsOn" {
              let doc = decodeOk pipelinePage

              Expect.equal
                  (PageDocument.parameterDependents doc)
                  (Map.ofList [ "store", Set.ofList [ "orders-7d" ] ])
                  "store re-resolves exactly orders-7d"
          } ]

[<Tests>]
let demandedTests =
    testList
        "Phase 2522 - the demanded projection"
        [ test "the presentation page reads what its requests declare, and no more" {
              Expect.equal
                  (demandedOf (decodeOk presentationPage))
                  { DemandedPage.empty with
                      Reads =
                          [ { Table = "sales.store"
                              Metrics = [ "orders"; "revenue" ]
                              Levels = [ "store" ] } ]
                      Kinds = [ "Box"; "Chart"; "Metric" ]
                      RequestKinds = [ "presentation" ] }
                  "hand-stated"
          }

          test "the pipeline page names its verbs, capabilities, endpoints and every request kind" {
              Expect.equal
                  (demandedOf (decodeOk pipelinePage))
                  { Reads =
                      [ { Table = "sales.category"
                          Metrics = [ "revenue"; "shoppers" ]
                          Levels = [] }
                        { Table = "sales.store"
                          Metrics = [ "orders" ]
                          Levels = [ "store" ] } ]
                    Verbs = [ "derive"; "groupBy" ]
                    Kinds = [ "Box"; "Button"; "DataGrid"; "Metric"; "Mount"; "Sparkline" ]
                    Capabilities = [ "export.csv"; "notify" ]
                    Endpoints = [ "/api/refresh" ]
                    RequestKinds = [ "host.lookup"; "pipeline"; "presentation" ] }
                  "hand-stated"
          }

          test "the demanded document round-trips through its canonical bytes" {
              let d = demandedOf (decodeOk pipelinePage)

              Expect.equal (DemandedPage.decode (DemandedPage.encode d)) (Ok d) "decode . encode"
          }

          test "check names each item beyond a host's coverage" {
              let d = demandedOf (decodeOk pipelinePage)

              let coverage =
                  { d with
                      Reads =
                          [ { Table = "sales.store"
                              Metrics = [ "orders"; "revenue" ]
                              Levels = [ "store" ] } ]
                      Capabilities = [ "notify" ]
                      RequestKinds = [ "pipeline"; "presentation" ] }

              Expect.equal
                  (DemandedPage.check coverage d)
                  (Error
                      { DemandedPage.empty with
                          Reads =
                              [ { Table = "sales.category"
                                  Metrics = [ "revenue"; "shoppers" ]
                                  Levels = [] } ]
                          Capabilities = [ "export.csv" ]
                          RequestKinds = [ "host.lookup" ] })
                  "the excess, in the read-set's vocabulary"

              Expect.equal (DemandedPage.check d d) (Ok()) "a page within its own reach"
          } ]

[<Tests>]
let signingTests =
    testList
        "Phase 2522 - the signed read-set"
        [ test "a signed page verifies by recomputation" {
              let doc = decodeOk presentationPage
              let signed = signOk doc

              match verify (Some "page-key") doc signed with
              | Ok v ->
                  Expect.equal v.Demanded (demandedOf doc) "the recomputed read-set"
                  Expect.equal v.TreeHash (PageDocument.treeHash doc) "the recomputed tree hash"
              | Error e -> failtestf "expected a verified page, got %A" e

              Expect.equal (SignedPage.decode (SignedPage.encode signed)) (Ok signed) "the record round-trips"
          }

          test "a page whose requests exceed its signed read-set is drift naming the excess" {
              let signed = signOk (decodeOk presentationPage)

              match verify (Some "page-key") (decodeOk Vectors.driftedPage) signed with
              | Error(PageVerifyRefusal.Drift d) ->
                  Expect.equal
                      d.Excess
                      { DemandedPage.empty with
                          Reads =
                              [ { Table = "sales.category"
                                  Metrics = [ "shoppers" ]
                                  Levels = [] } ] }
                      "the excess is the new table"

                  Expect.isTrue (DemandedPage.isEmpty d.Shortfall) "nothing was removed"
              | other -> failtestf "expected drift, got %A" other
          }

          test "a tree moved without moving its reach is a bad signature, with both tree hashes" {
              let signed = signOk (decodeOk presentationPage)
              let moved = decodeOk (presentationPage.Replace("Revenue by store", "Store revenue"))

              match verify (Some "page-key") moved signed with
              | Error(PageVerifyRefusal.BadSignature(carried, recomputed, _, _)) ->
                  Expect.notEqual carried recomputed "the tree hash moved"
              | other -> failtestf "expected a bad signature, got %A" other
          }

          test "a forged signature is a bad signature with agreeing hashes" {
              let doc = decodeOk presentationPage
              let signed = { signOk doc with Signature = "00" }

              match verify (Some "page-key") doc signed with
              | Error(PageVerifyRefusal.BadSignature(carried, recomputed, _, _)) ->
                  Expect.equal carried recomputed "the hashes agree"
              | other -> failtestf "expected a bad signature, got %A" other
          }

          test "a foreign key and no key are refused before anything is recomputed" {
              let doc = decodeOk presentationPage
              let signed = signOk doc

              match verify (Some "another-key") doc signed with
              | Error(PageVerifyRefusal.ForeignKey("page-key", "another-key")) -> ()
              | other -> failtestf "expected a foreign key, got %A" other

              match verify None doc signed with
              | Error PageVerifyRefusal.NoKey -> ()
              | other -> failtestf "expected the no-key refusal, got %A" other
          }

          test "a page with inline rows is not signed" {
              match SignedPage.sign (sinkFor "page-key") (decodeOk (snd Vectors.rules.[0])) with
              | Error(PageSignRefusal.PageRulesBroken ds) -> Expect.equal (codesOf ds) [ "FUARAN167" ] "inline rows"
              | other -> failtestf "expected the page rules to refuse, got %A" other
          } ]

[<Tests>]
let ruleTests =
    testList
        "Phase 2522 - the page-document validator mode"
        [ test "a chart with inline rows, a metric on state and a grid with static rows are refused by name" {
              let defectsOf (json: string) =
                  let doc = decodeOk json
                  PreEmitValidate.pageRuleDefects (doc.Requests |> Map.toList |> List.map fst |> Set.ofList) doc.Tree

              Expect.equal
                  (defectsOf (snd Vectors.rules.[0]))
                  [ PreEmitValidate.PreEmitDefect.PageInlineRows("inline-chart", "Chart", "source") ]
                  "chart"

              Expect.equal
                  (defectsOf (snd Vectors.rules.[1]))
                  [ PreEmitValidate.PreEmitDefect.PageSourceNotRequest("m", "Metric", "value", "a State binding") ]
                  "metric"

              Expect.equal
                  (defectsOf (snd Vectors.rules.[2]))
                  [ PreEmitValidate.PreEmitDefect.PageInlineRows("g", "DataGrid", "staticRows") ]
                  "grid"
          }

          test "a bound page passes both rules, and the ordinary walk is not judged by them" {
              let doc = decodeOk pipelinePage
              let keys = doc.Requests |> Map.toList |> List.map fst |> Set.ofList
              Expect.isEmpty (PreEmitValidate.pageRuleDefects keys doc.Tree) "bound"

              let inline' = decodeOk (snd Vectors.rules.[0])

              Expect.isFalse
                  (PreEmitValidate.validate inline'.Tree
                   |> Result.mapError codesOf
                   |> function
                       | Error codes -> List.contains "FUARAN167" codes
                       | Ok() -> false)
                  "an ordinary tree with inline rows is not a page"

              match PreEmitValidate.validatePage PreEmitValidate.ValidateOptions.defaults Set.empty inline'.Tree with
              | Error ds -> Expect.contains (codesOf ds) "FUARAN167" "the page mode judges it"
              | Ok() -> failtest "the page mode passed inline rows"
          }

          test
              "a chart reading its series from its rows is admitted over a request and refused over inline rows (Phase 2568)" {
              let pageCodes (doc: PageDocument) =
                  let keys = doc.Requests |> Map.toList |> List.map fst |> Set.ofList

                  match PreEmitValidate.validatePage PreEmitValidate.ValidateOptions.defaults keys doc.Tree with
                  | Error ds -> codesOf ds
                  | Ok() -> []

              let derived = decodeOk derivedSeriesPage

              for code in [ "FUARAN166"; "FUARAN167"; "FUARAN168" ] do
                  Expect.isFalse (List.contains code (pageCodes derived)) (code + ": the derived chart is bound")

              let inlineDerived = decodeOk (snd Vectors.rules.[3])
              let codes = pageCodes inlineDerived
              Expect.contains codes "FUARAN167" "the page rule refuses the inline rows"
              Expect.contains codes "FUARAN168" "and the chart rule names the unstated series"

              // The read-set is the request's: the demanded document does not
              // move when the series are read from the rows.
              Expect.equal
                  (demandedOf derived)
                  (demandedOf (decodeOk presentationPage))
                  "a derived chart demands what the authored one does"
          }

          test "a source's dependsOn naming a state key is a page parameter, not a dangling filter (Phase 3014)" {
              // The presentation page's chart re-resolves on `range`, a state key
              // its selector writes: WIRE_FORMAT 32.1's page parameters are state
              // keys and filter names, so no Filters chip need declare it.
              let doc = decodeOk presentationPage
              let keys = doc.Requests |> Map.toList |> List.map fst |> Set.ofList

              match PreEmitValidate.validatePage PreEmitValidate.ValidateOptions.defaults keys doc.Tree with
              | Error ds -> Expect.isFalse (List.contains "FUARAN075" (codesOf ds)) "no dangling filter in page mode"
              | Ok() -> ()

              // An ordinary tree keeps the rule: there a Query's dependsOn is a
              // filter edge, and a name no chip declares is still a typo.
              match PreEmitValidate.validate doc.Tree with
              | Error ds -> Expect.contains (codesOf ds) "FUARAN075" "the ordinary walk still names it"
              | Ok() -> failtest "the ordinary walk passed an undeclared filter edge"
          } ]

[<Tests>]
let schemaTests =
    testList
        "Phase 2522 - each source against its own request's schema"
        [ test "checkSources holds a chart to its source's schema and a metric to its own" {
              let doc = decodeOk presentationPage

              let schemas =
                  Map.ofList
                      [ "revenue-today", [ Field.create "revenue-today" FloatType ]
                        "revenue-by-store-30d", [ Field.create "day" StringType; Field.create "revenue" FloatType ] ]

              let defects = QueryBinding.checkSources schemas doc.Tree

              Expect.equal
                  (defects |> List.map (fun d -> d.Code, d.Location.NodeId, d.Location.Column))
                  [ QueryBinding.ColumnAbsentCode, "revenue-trend", "orders" ]
                  "only the chart's absent series is a fault"
          } ]

/// The card's three values as a compiled chart card computes them from the same
/// rows, written out by hand and independent of the projection code: the total of
/// the breakdown's revenue, the comparison's subjects in row order, and each
/// subject's relative change, a row without both days dropped and a zero first
/// day stating no change.
let private compiledCard () : obj * obj * obj =
    let breakdown, _ = breakdownRows
    let comparison, _ = comparisonRows

    let total = breakdown |> List.sumBy (fun r -> unbox<float> r.["revenue"])

    let legend: Row list =
        comparison
        |> List.map (fun r -> r.["subject"])
        |> List.distinct
        |> List.map (fun s -> Map.ofList [ "subject", s ])

    let changes: Row list =
        comparison
        |> List.choose (fun r ->
            match Map.tryFind "2026-10-29" r, Map.tryFind "2026-10-30" r with
            | Some before, Some after ->
                let b, a = unbox<float> before, unbox<float> after

                let row =
                    Map.ofList [ "subject", r.["subject"]; "2026-10-29", before; "2026-10-30", after ]

                Some(
                    if b = 0.0 then
                        row
                    else
                        Map.add "change" (cell ((a - b) / b)) row
                )
            | _ -> None)

    cell total, cell legend, cell changes

let private applied (outcomes: SourceOutcome list) : BindingSources =
    BindingSources.applyOutcomes BindingSources.empty outcomes

let private sourcesOfResults (results: Map<string, obj>) : BindingSources =
    { BindingSources.empty with
        QueryResults = results }

[<Tests>]
let projectionTests =
    testList
        "Phase 3014 - a per-key projection on the page wire"
        [ test "a projection page round-trips byte for byte, and a page without one is unchanged" {
              Expect.equal (canonicalOf (canonicalOf projectionPage)) (canonicalOf projectionPage) "idempotent"

              let doc = decodeOk projectionPage

              Expect.equal
                  (PageDocument.projections doc |> List.map fst)
                  [ "change"; "headline-total"; "stores" ]
                  "the three projections, in key order"

              // The Phase 2522 pages carry no projection, and their bytes are the
              // committed accept vectors': nothing in the codec moved for them.
              for page in [ presentationPage; pipelinePage; derivedSeriesPage ] do
                  Expect.isEmpty (PageDocument.projections (decodeOk page)) "no projection"
          }

          test "the demanded document names the projection kind and no read of its own" {
              let doc = decodeOk projectionPage
              let demanded = demandedOf doc
              Expect.contains demanded.RequestKinds "projection" "the kind is named"
              Expect.isOk (SignedPage.sign (sinkFor "page-key") doc) "the card signs"
          }

          test "each refusal is a named finding (FUARAN181, FUARAN182, FUARAN183)" {
              let codes json =
                  PageDocument.ruleDefects (decodeOk json) |> codesOf

              Expect.isEmpty (codes projectionPage) "the card is grounded"

              for id, json in Vectors.rules |> List.filter (fun (id, _) -> id.StartsWith "projection-") do
                  let found = codes json
                  Expect.isNonEmpty found id

                  Expect.all
                      found
                      (fun c -> List.contains c [ "FUARAN181"; "FUARAN182"; "FUARAN183" ])
                      (sprintf "%s: only the projection rules fire, found %A" id found)

              let expect payload code =
                  Expect.equal (codes (headlineAs payload)) [ code ] payload

              expect
                  """{"kind":"sum","node":"store-breakdown","of":{"field":"revenue"},"source":"comparison"}"""
                  "FUARAN181"

              expect """{"kind":"distinct","node":"changes","of":{"field":"subject"},"source":"change"}""" "FUARAN181"

              expect
                  """{"kind":"sum","node":"store-breakdown","of":{"field":"orders"},"source":"breakdown"}"""
                  "FUARAN182"

              expect """{"kind":"sum","node":"store-breakdown","of":{"series":1},"source":"breakdown"}""" "FUARAN182"

              expect
                  """{"kind":"sum","node":"store-breakdown","of":{"field":"subject"},"source":"breakdown"}"""
                  "FUARAN183"

              // A distinct over the axis is the legend's own reading, not a fault.
              Expect.isEmpty
                  (codes (
                      headlineAs
                          """{"kind":"distinct","node":"store-breakdown","of":{"field":"subject"},"source":"breakdown"}"""
                  ))
                  "distinct reads the axis"
          }

          test "an ungrounded projection refuses signing" {
              let broken =
                  decodeOk (
                      headlineAs
                          """{"kind":"sum","node":"store-breakdown","of":{"field":"orders"},"source":"breakdown"}"""
                  )

              match SignedPage.sign (sinkFor "page-key") broken with
              | Error(PageSignRefusal.PageRulesBroken ds) -> Expect.equal (codesOf ds) [ "FUARAN182" ] "named"
              | other -> failtestf "signed an ungrounded projection: %A" other
          }

          test "the card's values are what a compiled card computes from the same rows" {
              let doc = decodeOk projectionPage

              let results =
                  Map.ofList [ "breakdown", stored breakdownRows; "comparison", stored comparisonRows ]

              let outcomes =
                  PageDocument.project rowsOf evalPipeline doc (sourcesOfResults results)

              let total, legend, changes = compiledCard ()

              let value key =
                  outcomes
                  |> List.pick (function
                      | Ok(k, v, _) when k = key -> Some v
                      | _ -> None)

              Expect.equal (unbox<float> (value "headline-total")) (unbox<float> total) "headline total"
              Expect.equal (unbox<Row list> (value "stores")) (unbox<Row list> legend) "legend"
              Expect.equal (unbox<Row list> (value "change")) (unbox<Row list> changes) "change table"

              // Rendered: the page drawn from the projections is the page drawn
              // from the compiled card's own values, byte for byte.
              let render (extra: (string * obj) list) =
                  let sources =
                      { BindingSources.empty with
                          QueryResults =
                              Map.ofList (
                                  [ "breakdown", stored breakdownRows; "comparison", stored comparisonRows ]
                                  @ extra
                              ) }

                  Fuaran.UI.Renderer.Server.Render.render sources doc.Tree

              let fromProjections =
                  render (
                      outcomes
                      |> List.choose (function
                          | Ok(k, v, _) -> Some(k, v)
                          | Error _ -> None)
                  )

              let fromCard =
                  render [ "headline-total", total; "stores", legend; "change", changes ]

              Expect.equal fromProjections fromCard "the rendered card"
              Expect.notEqual (render []) fromProjections "the projections are what the card draws"
              Expect.stringContains fromProjections "north" "the legend renders"
          }

          test "a projection re-resolves with its source, and a refused source refuses it by name" {
              let doc = decodeOk projectionPage

              let sources =
                  { BindingSources.empty with
                      ParameterDependents = PageDocument.parameterDependents doc }

              Expect.isFalse
                  (sources.ParameterDependents
                   |> Map.exists (fun _ keys -> Set.contains "change" keys))
                  "no parameter names a projection"

              let resolve refuse : SourceResolver =
                  fun _ key ->
                      if Some key = refuse then
                          Error "the store is offline"
                      else
                          match key with
                          | "breakdown" -> Ok(ResolvedSource.ofValue (stored breakdownRows))
                          | "comparison" -> Ok(ResolvedSource.ofValue (stored comparisonRows))
                          | other -> failtestf "the host was asked for %s" other

              let range =
                  [ { Name = "range"
                      Value = Some(JStr "7d") } ]

              let keyOf (o: SourceOutcome) = BindingSources.outcomeSource o

              let outcomes =
                  PageDocument.reResolve rowsOf evalPipeline (resolve None) (fun _ _ -> []) doc sources range

              Expect.equal
                  (outcomes |> List.map keyOf)
                  [ "breakdown"; "comparison"; "change"; "headline-total"; "stores" ]
                  "the requests asked, then their projections computed"

              Expect.all outcomes Result.isOk "all resolved"

              let refused =
                  PageDocument.reResolve
                      rowsOf
                      evalPipeline
                      (resolve (Some "comparison"))
                      (fun _ _ -> [])
                      doc
                      sources
                      range

              let byKey = refused |> List.map (fun o -> keyOf o, o) |> Map.ofList

              Expect.isOk byKey.["headline-total"] "its source resolved"

              for key in [ "change"; "stores" ] do
                  match byKey.[key] with
                  | Error r -> Expect.stringContains r.Reason "'comparison'" (key + " names its source")
                  | Ok _ -> failtestf "%s was computed over a refused source" key

              // Applied, a refused projection is a refusal the slot reads, never
              // the value it held before.
              let after = applied refused
              Expect.isTrue (after.QueryResults.["change"] :? SourceRefusal) "stored as a refusal"
          }

          test "a series position the rows do not reach is refused when they resolve" {
              let doc = decodeOk projectionPage

              let oneSeries: Row list * string list =
                  [ Map.ofList [ "subject", cell "north"; "2026-10-30", cell 1.0 ] ], []

              match
                  PageDocument.project
                      rowsOf
                      evalPipeline
                      doc
                      (sourcesOfResults (Map.ofList [ "comparison", stored oneSeries ]))
                  |> List.find (fun o -> BindingSources.outcomeSource o = "change")
              with
              | Error r -> Expect.stringContains r.Reason "series 1" "named"
              | Ok v -> failtestf "computed %A" v
          } ]

[<Tests>]
let resultRowsTests =
    testList
        "Phase 3236 - a stored result read as rows"
        [ test "every source the projection vectors carry reads back as its rows and the order the chart draws" {
              for id, _, sources in Vectors.projects do
                  for key, (rows, columns), _ in sources do
                      let result = stored (rows, columns)
                      let at = sprintf "%s / %s" id key

                      match rowsOf result with
                      | Error reason -> failtestf "%s: refused: %s" at reason
                      | Ok(read, order) ->
                          Expect.equal read rows (at + ": the rows, in source order")
                          Expect.equal order columns (at + ": the stated column order")

                          // The chart lowering's own reading of the same result.
                          let drawn = unbox<Row seq> result
                          let axis = if key = "trend" then "day" else "subject"

                          Expect.equal
                              (ChartSeries.derivedIn order axis read)
                              (Charts.derivedSeriesFields axis drawn)
                              (at + ": the series a projection addresses are the chart's")
          }

          test "a sequence of rows that states no order reads with none" {
              let rows = fst comparisonRows

              for shape, result in
                  [ "list", cell rows
                    "array", cell (Array.ofList rows)
                    "seq", cell (Seq.ofList rows)
                    "empty", cell ([]: Row list) ] do
                  let expected = if shape = "empty" then [] else rows
                  Expect.equal (rowsOf result) (Ok(expected, [])) shape
          }

          test "a result that is not rows is refused, never read as empty" {
              let table: Fuaran.Core.Table =
                  { Schema = [ Fuaran.Core.Field.create "revenue" Fuaran.Core.FloatType ]
                    Columns =
                      [ Fuaran.Core.Column.ofFloats "revenue" (Fuaran.Core.Vector.ofList [ 1.0 ]) Fuaran.Core.AllValid ] }

              let withAHole: Row list =
                  [ Map.ofList [ "revenue", cell 1.0 ]; Unchecked.defaultof<Row> ]

              for shape, result, says in
                  [ "no value", Unchecked.defaultof<obj>, "no value"
                    "a number", cell 42.0, "not a sequence of rows"
                    "text", cell "north", "not a sequence of rows"
                    "a table", cell table, "TableRows.OfTable"
                    "a list of values", cell [ box "north" ], "not a sequence of rows"
                    "a missing row", cell withAHole, "member 1" ] do
                  match rowsOf result with
                  | Error reason -> Expect.stringContains reason says shape
                  | Ok read -> failtestf "%s read as %A" shape read

              // Through the page: the projections over it are refused, naming
              // their source, rather than computed over no rows.
              let outcomes =
                  PageDocument.project
                      rowsOf
                      evalPipeline
                      (decodeOk projectionPage)
                      (sourcesOfResults (Map.ofList [ "breakdown", cell 42.0 ]))

              match outcomes with
              | [ Error r ] ->
                  Expect.equal r.Source "headline-total" "the projection over it"
                  Expect.stringContains r.Reason "'breakdown' does not read as rows" "names the source"
              | other -> failtestf "computed %A" other
          } ]

[<Tests>]
let wholeCardPipelineProjectionTests =
    testList
        "Phase 3368 - whole chart cards as signed stored pages"
        [ test
              "compared breakdown card signs, validates, and renders identical figures and dated labels on two days with the stored page unchanged" {
              let pageBytes = WholeCardPipelineFixture.comparedBreakdownStoredPageJson
              let doc = decodeOk pageBytes
              Expect.equal (PageDocument.encode doc) pageBytes "canonical round-trip"
              Expect.isEmpty (PageDocument.ruleDefects doc) "grounded page rules"

              let keys = doc.Requests |> Map.toList |> List.map fst |> Set.ofList

              Expect.isOk
                  (PreEmitValidate.validatePage PreEmitValidate.ValidateOptions.defaults keys doc.Tree)
                  "passes whole page-document validator mode"

              let signed = signOk doc

              // Day 1 facts: 2024-09-09 against 2024-09-08 (south had 0 before; east missing before).
              let day1: Row list * string list =
                  [ Map.ofList [ "subject", cell "north"; "2024-09-08", cell 100.0; "2024-09-09", cell 120.0 ]
                    Map.ofList [ "subject", cell "south"; "2024-09-08", cell 0.0; "2024-09-09", cell 30.0 ]
                    Map.ofList [ "subject", cell "east"; "2024-09-09", cell 15.0 ] ],
                  [ "subject"; "2024-09-08"; "2024-09-09" ]

              // Day 2 facts: 2024-09-10 against 2024-09-09 (brand-new store 'west' appears; stored page unchanged!).
              let day2: Row list * string list =
                  [ Map.ofList [ "subject", cell "north"; "2024-09-09", cell 120.0; "2024-09-10", cell 150.0 ]
                    Map.ofList [ "subject", cell "south"; "2024-09-09", cell 30.0; "2024-09-10", cell 45.0 ]
                    Map.ofList [ "subject", cell "east"; "2024-09-09", cell 15.0; "2024-09-10", cell 25.0 ]
                    Map.ofList [ "subject", cell "west"; "2024-09-09", cell 35.0; "2024-09-10", cell 40.0 ] ],
                  [ "subject"; "2024-09-09"; "2024-09-10" ]

              for label, facts, expectedLabel, expectedAgainst, expectedHeading in
                  [ "day 1", day1, "Total, 2024-09-09", "against 2024-09-08", "2024-09-09 against 2024-09-08"
                    "day 2", day2, "Total, 2024-09-10", "against 2024-09-09", "2024-09-10 against 2024-09-09" ] do
                  let reloaded = decodeOk pageBytes

                  Expect.isOk
                      (verify (Some "page-key") reloaded signed)
                      (label + ": verified against unchanged signature")

                  let initial = sourcesOfResults (Map.ofList [ "comparison", stored facts ])
                  let outcomes = PageDocument.project rowsOf evalPipeline reloaded initial
                  Expect.all outcomes Result.isOk (label + ": all projections resolved")

                  let storedSources = BindingSources.applyOutcomes initial outcomes

                  let storedHtml = Fuaran.UI.Renderer.Server.Render.render storedSources reloaded.Tree

                  let compiledNode, compiledSources =
                      WholeCardPipelineFixture.compiledComparedBreakdownCard facts

                  let compiledHtml =
                      Fuaran.UI.Renderer.Server.Render.render compiledSources compiledNode

                  Expect.stringContains storedHtml expectedLabel (label + ": dated headline label")
                  Expect.stringContains storedHtml expectedAgainst (label + ": dated subtext")
                  Expect.stringContains storedHtml expectedHeading (label + ": dated table heading")

                  Expect.equal
                      (storedHtml.Replace(" dir=\"auto\"", ""))
                      compiledHtml
                      (label + ": stored card equals compiled card HTML byte for byte")
          }

          test
              "trend card signs, validates, and renders identical headline, 7-day change, legend, and dated labels on two days with 1 chart and the stored page unchanged" {
              let pageBytes = WholeCardPipelineFixture.trendStoredPageJson
              let doc = decodeOk pageBytes
              Expect.equal (PageDocument.encode doc) pageBytes "canonical round-trip"
              Expect.isEmpty (PageDocument.ruleDefects doc) "grounded page rules"

              let keys = doc.Requests |> Map.toList |> List.map fst |> Set.ofList

              Expect.isOk
                  (PreEmitValidate.validatePage PreEmitValidate.ValidateOptions.defaults keys doc.Tree)
                  "passes whole page-document validator mode"

              let signed = signOk doc

              // Day 1 facts: 2024-09-02..2024-09-09 over 3 sites (north, south, east).
              let day1: Row list * string list =
                  [ Map.ofList
                        [ "day", cell "2024-09-02"
                          "north", cell 100.0
                          "south", cell 50.0
                          "east", cell 30.0 ]
                    Map.ofList
                        [ "day", cell "2024-09-05"
                          "north", cell 110.0
                          "south", cell 55.0
                          "east", cell 35.0 ]
                    Map.ofList
                        [ "day", cell "2024-09-09"
                          "north", cell 120.0
                          "south", cell 60.0
                          "east", cell 36.0 ] ],
                  [ "day"; "north"; "south"; "east" ]

              // Day 2 facts: 2024-09-03..2024-09-10 with a 4th site 'west' added; stored page unchanged!
              let day2: Row list * string list =
                  [ Map.ofList
                        [ "day", cell "2024-09-03"
                          "north", cell 90.0
                          "south", cell 40.0
                          "east", cell 30.0
                          "west", cell 40.0 ]
                    Map.ofList
                        [ "day", cell "2024-09-09"
                          "north", cell 120.0
                          "south", cell 60.0
                          "east", cell 36.0
                          "west", cell 44.0 ]
                    Map.ofList
                        [ "day", cell "2024-09-10"
                          "north", cell 130.0
                          "south", cell 65.0
                          "east", cell 40.0
                          "west", cell 25.0 ] ],
                  [ "day"; "north"; "south"; "east"; "west" ]

              for label, facts, expectedLabel, expectedAgainst, expectedLegendHeading in
                  [ "day 1", day1, "All sites, 2024-09-09", "against 2024-09-02", "On 2024-09-09"
                    "day 2", day2, "All sites, 2024-09-10", "against 2024-09-03", "On 2024-09-10" ] do
                  let reloaded = decodeOk pageBytes

                  Expect.isOk
                      (verify (Some "page-key") reloaded signed)
                      (label + ": verified against unchanged signature")

                  let initial = sourcesOfResults (Map.ofList [ "trend", stored facts ])
                  let outcomes = PageDocument.project rowsOf evalPipeline reloaded initial
                  Expect.all outcomes Result.isOk (label + ": all projections resolved")

                  let storedSources = BindingSources.applyOutcomes initial outcomes

                  let storedHtml = Fuaran.UI.Renderer.Server.Render.render storedSources reloaded.Tree
                  let compiledNode, compiledSources = WholeCardPipelineFixture.compiledTrendCard facts

                  let compiledHtml =
                      Fuaran.UI.Renderer.Server.Render.render compiledSources compiledNode

                  Expect.stringContains storedHtml expectedLabel (label + ": dated headline label")
                  Expect.stringContains storedHtml expectedAgainst (label + ": dated subtext")
                  Expect.stringContains storedHtml expectedLegendHeading (label + ": dated legend heading")

                  Expect.equal
                      (storedHtml.Replace(" dir=\"auto\"", ""))
                      compiledHtml
                      (label + ": stored trend card equals compiled trend card HTML byte for byte")
          }

          test
              "DemandedPage.ofDocument includes pipeline projection step verbs, adds no Reads, and check reports excess verbs" {
              let compared = decodeOk WholeCardPipelineFixture.comparedBreakdownStoredPageJson
              let trend = decodeOk WholeCardPipelineFixture.trendStoredPageJson
              let dCompared = demandedOf compared
              let dTrend = demandedOf trend

              Expect.equal
                  dCompared.Reads
                  [ { Table = "sales.site"
                      Metrics = [ "revenue" ]
                      Levels = [ "store" ] } ]
                  "pipeline projections add no table reads of their own"

              Expect.equal
                  dCompared.Verbs
                  [ "derive"; "filter"; "groupBy"; "limit"; "project" ]
                  "compared breakdown verbs sorted and distinct"

              Expect.equal
                  dTrend.Verbs
                  [ "derive"; "filter"; "groupBy"; "limit"; "project"; "sort"; "window" ]
                  "trend card verbs include sort and window"

              let hostWithoutWindow =
                  { dTrend with
                      Verbs = dTrend.Verbs |> List.filter ((<>) "window") }

              Expect.equal
                  (DemandedPage.check hostWithoutWindow dTrend)
                  (Error
                      { DemandedPage.empty with
                          Verbs = [ "window" ] })
                  "coverage check sees excess pipeline projection verbs"
          }

          test
              "FUARAN220, FUARAN221 and FUARAN222 refuse invalid pipeline projections at validation, signing and layer fold" {
              let codes json =
                  PageDocument.ruleDefects (decodeOk json) |> codesOf

              for id, expectedCode in
                  [ "pipeline-projection-over-a-projection", "FUARAN220"
                    "pipeline-projection-source-absent", "FUARAN220"
                    "pipeline-projection-disallowed-join", "FUARAN221"
                    "pipeline-projection-disallowed-union", "FUARAN221"
                    "pipeline-projection-exceeds-step-bound", "FUARAN222" ] do
                  let json =
                      Vectors.rules |> List.pick (fun (k, v) -> if k = id then Some v else None)

                  Expect.equal (codes json) [ expectedCode ] id

                  match SignedPage.sign (sinkFor "page-key") (decodeOk json) with
                  | Error(PageSignRefusal.PageRulesBroken ds) ->
                      Expect.equal (codesOf ds) [ expectedCode ] (id + ": sign refused")
                  | other -> failtestf "%s: expected sign refusal %s, got %A" id expectedCode other

              // PageDocument.foldLayers refuses a layer that introduces a disallowed pipeline projection.
              let baseDoc = decodeOk projectionPage

              let joinStepJson =
                  Canonical.write Rendering.CrossHost WholeCardPipelineFixture.disallowedJoinStep

              let badLayerJson =
                  sprintf
                      """{"kind":"pageLayers","layers":[{"name":"team","ops":[{"$type":"SetRequest","key":"headline-total","request":{"kind":"projection","payload":{"kind":"pipeline","output":"table","source":"breakdown","steps":[%s]}}}] ,"principal":"team"}],"version":1}"""
                      joinStepJson

              match Fuaran.UI.OpStream.Abstractions.PageLayers.decode badLayerJson with
              | Error e -> failtestf "layer decode failed: %A" e
              | Ok layers ->
                  match Fuaran.UI.OpStream.Abstractions.PageDocument.foldLayers layers baseDoc with
                  | Error(Fuaran.UI.OpStream.Abstractions.FoldRefusal.PageRulesBroken(Some "team", ds)) ->
                      Expect.equal (codesOf ds) [ "FUARAN221" ] "layer fold refuses FUARAN221"
                  | other -> failtestf "expected FoldRefusal.PageRulesBroken FUARAN221, got %A" other
          }

          test
              "chartless KPI card renders number and text pipeline projections in Text and Metric Comparisons slots, and reResolve clears stale scalars on empty or refused runs" {
              let gbp0 = CellFormat.Currency("GBP", Some 0, None)
              let pct1 = CellFormat.Percent(Some 1, None)

              let textNode: Node<obj> =
                  { (Fuaran.text "kpi-banner" "") with
                      Kind = NodeKind.Text { Text = WholeCardPipelineFixture.boundText "banner-text" } }

              let metricNode: Node<obj> =
                  Fuaran.metric
                      "kpi-tile"
                      { Defaults.metric with
                          Label = TextSource.Literal "Net revenue"
                          Value = WholeCardPipelineFixture.queryFloat "net-total"
                          Format = gbp0
                          Comparisons =
                              [ { Label = WholeCardPipelineFixture.boundText "comp-label"
                                  Value = WholeCardPipelineFixture.queryFloat "comp-change"
                                  Format = pct1
                                  Polarity = TrendPolarity.HigherIsBetter } ] }

              let tree =
                  Fuaran.box
                      "kpi-card"
                      { Defaults.box with
                          Children = [ textNode; metricNode ] }

              let posEq p =
                  Fuaran.Compute.Binary(
                      Fuaran.Compute.Eq,
                      Fuaran.Compute.Col "position",
                      Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Cell.Int p)
                  )

              let requests =
                  JObj
                      [ "banner-text",
                        WholeCardPipelineFixture.pipelineRequestJson
                            "kpi"
                            "text"
                            [ Fuaran.Compute.Filter(posEq 0)
                              Fuaran.Compute.Limit(Fuaran.Compute.Slot.Lit 1, Fuaran.Compute.Slot.Lit 0)
                              Fuaran.Compute.Derive(
                                  "msg",
                                  Fuaran.Compute.ApplyFn(
                                      Fuaran.Compute.Concat,
                                      [ Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Cell.Str "Selected ")
                                        Fuaran.Compute.Col "series" ]
                                  )
                              )
                              Fuaran.Compute.Project [ "msg", "msg" ] ]
                        "comp-change",
                        WholeCardPipelineFixture.pipelineRequestJson
                            "kpi"
                            "number"
                            [ Fuaran.Compute.Filter(
                                  Fuaran.Compute.Binary(
                                      Fuaran.Compute.And,
                                      posEq 1,
                                      Fuaran.Compute.Binary(
                                          Fuaran.Compute.Ne,
                                          Fuaran.Compute.Col "value",
                                          Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Cell.Float 0.0)
                                      )
                                  )
                              )
                              Fuaran.Compute.Project [ "value", "value" ] ]
                        "comp-label",
                        WholeCardPipelineFixture.pipelineRequestJson
                            "kpi"
                            "text"
                            [ Fuaran.Compute.Filter(
                                  Fuaran.Compute.Binary(
                                      Fuaran.Compute.And,
                                      posEq 1,
                                      Fuaran.Compute.Binary(
                                          Fuaran.Compute.Ne,
                                          Fuaran.Compute.Col "value",
                                          Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Cell.Float 0.0)
                                      )
                                  )
                              )
                              Fuaran.Compute.Derive(
                                  "lbl",
                                  Fuaran.Compute.ApplyFn(
                                      Fuaran.Compute.Concat,
                                      [ Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Cell.Str "vs ")
                                        Fuaran.Compute.Col "series" ]
                                  )
                              )
                              Fuaran.Compute.Project [ "lbl", "lbl" ] ]
                        "kpi", WholeCardPipelineFixture.presentationJson "comparison" "store" [ "day" ]
                        "net-total",
                        WholeCardPipelineFixture.pipelineRequestJson
                            "kpi"
                            "number"
                            [ Fuaran.Compute.Filter(posEq 0); Fuaran.Compute.Project [ "value", "value" ] ] ]

              let pageJson =
                  Canonical.write
                      Rendering.CrossHost
                      (JObj
                          [ "kind", JStr "pageDocument"
                            "provenance",
                            (match Canonical.read provenance with
                             | Ok p -> p
                             | Error e -> failwithf "%A" e)
                            "requests", requests
                            "tree", Generated.encodeNodeJson tree
                            "version", JInt 1 ])

              let doc = decodeOk pageJson
              Expect.isEmpty (PageDocument.ruleDefects doc) "chartless KPI card passes page rules"
              Expect.isOk (SignedPage.sign (sinkFor "page-key") doc) "chartless KPI card signs without any chart"

              // Multi-metric KPI row with no category/time column: both columns are numeric series!
              let fullFacts: Row list * string list =
                  [ Map.ofList [ "2024-09-09", cell 250.0; "delta", cell 0.25 ] ], [ "2024-09-09"; "delta" ]

              let initial =
                  { BindingSources.empty with
                      ParameterDependents = PageDocument.parameterDependents doc
                      QueryResults = Map.ofList [ "kpi", stored fullFacts ] }

              let outcomes1 = PageDocument.project rowsOf evalPipeline doc initial
              Expect.all outcomes1 Result.isOk "first run resolves all 4 projections"

              let sources1 = BindingSources.applyOutcomes initial outcomes1

              let html1 = Fuaran.UI.Renderer.Server.Render.render sources1 doc.Tree
              Expect.stringContains html1 "Selected 2024-09-09" "Text slot reads text projection"
              Expect.stringContains html1 "vs delta" "Metric comparison label reads text projection"
              Expect.stringContains html1 "25.0%" "Metric comparison value reads number projection"

              // Re-resolve where `delta` is 0.0 -> `comp-change` and `comp-label` filter to 0 rows (Cell.Null),
              // overwriting the old "25.0%" and "vs delta" so no stale figure stands!
              let zeroDeltaFacts: Row list * string list =
                  [ Map.ofList [ "2024-09-10", cell 300.0; "delta", cell 0.0 ] ], [ "2024-09-10"; "delta" ]

              let outcomes2 =
                  PageDocument.reResolve
                      rowsOf
                      evalPipeline
                      (fun _ _ -> Ok(ResolvedSource.ofValue (stored zeroDeltaFacts)))
                      (fun _ _ -> [])
                      doc
                      sources1
                      [ { Name = "day"
                          Value = Some(JStr "2024-09-10") } ]

              let sources2 = BindingSources.applyOutcomes sources1 outcomes2

              Expect.equal
                  sources2.QueryResults.["comp-change"]
                  (box Fuaran.Core.Cell.Null)
                  "empty number stored as Cell.Null"

              Expect.equal
                  sources2.QueryResults.["comp-label"]
                  (box Fuaran.Core.Cell.Null)
                  "empty text stored as Cell.Null"

              let html2 = Fuaran.UI.Renderer.Server.Render.render sources2 doc.Tree
              Expect.stringContains html2 "Selected 2024-09-10" "updated date rendered"
              Expect.isFalse (html2.Contains "25.0%") "stale comparison percentage cleared"
              Expect.isFalse (html2.Contains "vs delta") "stale comparison label cleared"

              // Re-resolve when `kpi` is refused -> every projection over `kpi` becomes a SourceRefusal.
              let outcomes3 =
                  PageDocument.reResolve
                      rowsOf
                      evalPipeline
                      (fun _ _ -> Error "backend unavailable")
                      (fun _ _ -> [])
                      doc
                      sources2
                      [ { Name = "day"
                          Value = Some(JStr "2024-09-11") } ]

              let sources3 = BindingSources.applyOutcomes sources2 outcomes3

              Expect.isTrue
                  (sources3.QueryResults.["net-total"] :? SourceRefusal)
                  "refused source overwrites net-total with SourceRefusal"

              Expect.isTrue
                  (sources3.QueryResults.["banner-text"] :? SourceRefusal)
                  "refused source overwrites banner-text with SourceRefusal"
          }

          test "runtime row and row-step budget breaches and absent IComputeEvaluator refuse deterministically" {
              let steps20 = List.replicate 20 Fuaran.Compute.Transform.Distinct
              let doc = decodeOk (WholeCardPipelineFixture.chartlessPipelinePage "table" steps20)

              // 25,001 rows x 1 series = 25,001 rows (under 50,000), times 20 steps = 500,020 row-steps (> 500,000)!
              let rows25001: Row list * string list =
                  List.init 25001 (fun i -> Map.ofList [ "subject", cell (string i); "revenue", cell 1.0 ]),
                  [ "subject"; "revenue" ]

              match
                  PageDocument.project
                      rowsOf
                      evalPipeline
                      doc
                      (sourcesOfResults (Map.ofList [ "facts", stored rows25001 ]))
              with
              | [ Error r ] ->
                  Expect.equal r.Source "figure" "names the projection key"
                  Expect.stringContains r.Reason "Transform evaluation budget exceeded" "names the deterministic budget"
                  Expect.stringContains r.Reason "500020 row-steps" "names observed row-steps"
              | other -> failtestf "expected row-steps budget refusal, got %A" other

              // `BindingResolver.pagePipelineEvaluatorFor` honours per-BindingSources override and refuses cleanly when cleared.
              let simpleDoc =
                  decodeOk (
                      WholeCardPipelineFixture.chartlessPipelinePage "number" WholeCardPipelineFixture.sumValueSteps
                  )

              let overriddenSources =
                  Fuaran.UI.Renderer.BindingResolver.withComputeEvaluator
                      Fuaran.UI.Renderer.BindingResolver.defaultComputeEvaluator
                      BindingSources.empty

              try
                  Fuaran.UI.Renderer.BindingResolver.clearComputeEvaluator ()

                  // Without an installed process evaluator, `pagePipelineEvaluator` refuses deterministically.
                  match
                      PageDocument.project
                          rowsOf
                          Fuaran.UI.Renderer.BindingResolver.pagePipelineEvaluator
                          simpleDoc
                          (sourcesOfResults (Map.ofList [ "facts", stored breakdownRows ]))
                  with
                  | [ Error r ] ->
                      Expect.stringContains r.Reason "No compute evaluator is registered" "clean refusal when absent"
                  | other -> failtestf "expected missing-evaluator refusal, got %A" other

                  // Per-BindingSources override still evaluates while process default is cleared!
                  match
                      PageDocument.project
                          rowsOf
                          (Fuaran.UI.Renderer.BindingResolver.pagePipelineEvaluatorFor overriddenSources)
                          simpleDoc
                          (sourcesOfResults (Map.ofList [ "facts", stored breakdownRows ]))
                  with
                  | [ Ok("figure", v, _) ] ->
                      Expect.equal (unbox<float> v) 167.5 "per-BindingSources override evaluated"
                  | other -> failtestf "expected per-sources override to evaluate, got %A" other
              finally
                  Fuaran.UI.Renderer.BindingResolver.resetComputeEvaluator ()
          } ]
    |> testSequenced

[<Tests>]
let disclosureAndAccountTests =
    testList
        "D113 - answer disclosure account: withheld totals, dynamic chart marks, notes, completeness visibility and re-resolution"
        [ test
              "breakdown card with one withheld figure signs, shows no complete total on sum or pipeline, and shows the host note; with nothing left out shows the total and no note" {
              let pageBytes = DisclosureCardFixtures.breakdownDisclosureStoredPageJson
              let doc = decodeOk pageBytes
              Expect.equal (PageDocument.encode doc) pageBytes "canonical round-trip"
              Expect.isEmpty (PageDocument.ruleDefects doc) "passes page and projection rules"

              let keys = doc.Requests |> Map.toList |> List.map fst |> Set.ofList

              Expect.isOk
                  (PreEmitValidate.validatePage PreEmitValidate.ValidateOptions.defaults keys doc.Tree)
                  "passes whole page-document validator mode"

              let signed = signOk doc
              Expect.isOk (verify (Some "page-key") doc signed) "verifies signed read-set"

              // 1. Withheld facts: North = 120, East = 80 (partial sum would be 200!), South withheld.
              let partialFacts: Row list * string list =
                  [ Map.ofList [ "subject", cell "north"; "revenue", cell 120.0 ]
                    Map.ofList [ "subject", cell "east"; "revenue", cell 80.0 ] ],
                  [ "subject"; "revenue" ]

              let withheldNote = "South store withheld (fewer than 5 transactions)"

              let withheldInitial =
                  BindingSources.applyOutcomes
                      { BindingSources.empty with
                          ParameterDependents = PageDocument.parameterDependents doc }
                      [ Ok(
                            "breakdown",
                            stored partialFacts,
                            { Complete = false
                              Marks = []
                              Notes = [ withheldNote ] }
                        ) ]

              let withheldProjections =
                  PageDocument.project rowsOf evalPipeline doc withheldInitial

              Expect.all withheldProjections Result.isOk "all projections succeed over incomplete answer"

              let withheldSources =
                  BindingSources.applyOutcomes withheldInitial withheldProjections

              // Neither `sum` nor `pipeline` (`output: "number"`) may state 200 as the total!
              Expect.equal
                  withheldSources.QueryResults.["sum-total"]
                  (box Fuaran.Core.Cell.Null)
                  "sum answers Cell.Null when source Complete = false"

              Expect.equal
                  withheldSources.QueryResults.["pipeline-total"]
                  (box Fuaran.Core.Cell.Null)
                  "number pipeline answers Cell.Null when source Complete = false"

              Expect.equal withheldSources.QueryResults.["is-complete"] (box false) "complete -> false"
              Expect.equal withheldSources.QueryResults.["is-incomplete"] (box true) "complete negate -> true"
              Expect.equal withheldSources.QueryResults.["has-notes"] (box true) "notes boolean -> true"
              Expect.equal withheldSources.QueryResults.["notes-text"] (box withheldNote) "notes text verbatim"

              let withheldHtml = Fuaran.UI.Renderer.Server.Render.render withheldSources doc.Tree

              Expect.isFalse
                  (withheldHtml.Contains "GBP 200")
                  "partial sum GBP 200 is NEVER stated in rendered card HTML"

              Expect.stringContains
                  withheldHtml
                  "<div class=\"fuaran-metric-value\">—</div>"
                  "ungated sum metric renders unresolved em-dash placeholder rather than partial total"

              Expect.isFalse
                  (withheldHtml.Contains "breakdown-complete-summary")
                  "Visible-gated complete summary metric is omitted when incomplete"

              Expect.stringContains withheldHtml withheldNote "host disclosure note is rendered verbatim"
              Expect.stringContains withheldHtml "breakdown-notes-callout" "notes callout is visible"
              Expect.stringContains withheldHtml "breakdown-notes-grid" "notes table is visible"

              // 2. Same stored page with nothing left out (`Complete = true`, `Marks = []`, `Notes = []`):
              //    shows complete total (£245) and NO note!
              let completeFacts: Row list * string list =
                  [ Map.ofList [ "subject", cell "north"; "revenue", cell 120.0 ]
                    Map.ofList [ "subject", cell "east"; "revenue", cell 80.0 ]
                    Map.ofList [ "subject", cell "south"; "revenue", cell 45.0 ] ],
                  [ "subject"; "revenue" ]

              let completeInitial =
                  BindingSources.applyOutcomes
                      { BindingSources.empty with
                          ParameterDependents = PageDocument.parameterDependents doc }
                      [ Ok("breakdown", stored completeFacts, SourceAccount.complete) ]

              let completeProjections =
                  PageDocument.project rowsOf evalPipeline doc completeInitial

              Expect.all completeProjections Result.isOk "all projections succeed over complete answer"

              let completeSources =
                  BindingSources.applyOutcomes completeInitial completeProjections

              Expect.equal completeSources.QueryResults.["sum-total"] (box 245.0) "sum total 245"
              Expect.equal completeSources.QueryResults.["pipeline-total"] (box 245.0) "pipeline total 245"
              Expect.equal completeSources.QueryResults.["is-complete"] (box true) "complete -> true"
              Expect.equal completeSources.QueryResults.["is-incomplete"] (box false) "complete negate -> false"
              Expect.equal completeSources.QueryResults.["has-notes"] (box false) "notes boolean -> false"
              Expect.equal completeSources.QueryResults.["notes-text"] (box Fuaran.Core.Cell.Null) "empty notes -> Null"
              Expect.equal completeSources.QueryResults.["notes-rows"] (box ([]: Row list)) "empty notes table -> []"

              let completeHtml = Fuaran.UI.Renderer.Server.Render.render completeSources doc.Tree

              Expect.stringContains completeHtml "GBP 245" "complete total GBP 245 is rendered"
              Expect.stringContains completeHtml "breakdown-complete-summary" "Visible-gated complete summary shown"

              Expect.isFalse (completeHtml.Contains "breakdown-notes-callout") "notes callout omitted when Notes = []"

              Expect.isFalse (completeHtml.Contains "breakdown-notes-grid") "notes grid omitted when Complete = true"

              Expect.isFalse (completeHtml.Contains withheldNote) "no note text rendered when Notes = []"
          }

          test
              "trend card with one day not drawn renders the compiled chart's dynamic mark byte-for-byte, and renders unchanged when Marks is empty" {
              let pageBytes = WholeCardPipelineFixture.trendStoredPageJson
              let doc = decodeOk pageBytes
              let signed = signOk doc
              Expect.isOk (verify (Some "page-key") doc signed) "verifies signed trend page"

              let facts = WholeCardPipelineFixture.trendDay1Facts

              let missingDayMark =
                  ChartAnnotation.EventMarker(
                      ChartAnnotationX.Date "2024-09-06",
                      Some(TextSource.Literal "Day not drawn")
                  )

              // 1. Stored trend card with dynamic `Marks = [missingDayMark]` on `"trend"`.
              let markedInitial =
                  BindingSources.applyOutcomes
                      BindingSources.empty
                      [ Ok(
                            "trend",
                            stored facts,
                            { Complete = true
                              Marks = [ missingDayMark ]
                              Notes = [] }
                        ) ]

              let markedProjections = PageDocument.project rowsOf evalPipeline doc markedInitial
              let markedSources = BindingSources.applyOutcomes markedInitial markedProjections

              let storedMarkedHtml =
                  Fuaran.UI.Renderer.Server.Render.render markedSources doc.Tree

              // Compiled twin carrying `[missingDayMark]` directly on `ChartSpec.Annotations`.
              let compiledBaseNode, compiledSources =
                  WholeCardPipelineFixture.compiledTrendCard facts

              let compiledMarkedNode: Node<obj> =
                  match compiledBaseNode.Kind with
                  | NodeKind.Box boxSpec ->
                      let children =
                          boxSpec.Children
                          |> List.map (fun child ->
                              match child.Kind with
                              | NodeKind.Chart chartSpec ->
                                  { child with
                                      Kind =
                                          NodeKind.Chart
                                              { chartSpec with
                                                  Annotations = Some [ missingDayMark ] } }
                              | _ -> child)

                      { compiledBaseNode with
                          Kind = NodeKind.Box { boxSpec with Children = children } }
                  | _ -> compiledBaseNode

              let compiledMarkedHtml =
                  Fuaran.UI.Renderer.Server.Render.render compiledSources compiledMarkedNode

              Expect.stringContains storedMarkedHtml "Day not drawn" "dynamic chart mark label rendered in SVG"

              Expect.equal
                  (storedMarkedHtml.Replace(" dir=\"auto\"", ""))
                  compiledMarkedHtml
                  "stored trend card with dynamic Marks equals compiled card with ChartSpec.Annotations byte-for-byte"

              // 2. Same stored trend card with `Marks = []` renders 100% unchanged from no-account sources.
              let plainSources =
                  let initPlain = sourcesOfResults (Map.ofList [ "trend", stored facts ])

                  PageDocument.project rowsOf evalPipeline doc initPlain
                  |> BindingSources.applyOutcomes initPlain

              let unmarkedInitial =
                  BindingSources.applyOutcomes
                      BindingSources.empty
                      [ Ok("trend", stored facts, SourceAccount.complete) ]

              let unmarkedSources =
                  PageDocument.project rowsOf evalPipeline doc unmarkedInitial
                  |> BindingSources.applyOutcomes unmarkedInitial

              Expect.isTrue
                  (obj.ReferenceEquals(unmarkedSources.SourceAccounts, BindingSources.empty.SourceAccounts))
                  "Marks = [] / Complete = true / Notes = [] keeps SourceAccounts empty"

              Expect.equal
                  (Fuaran.UI.Renderer.Server.Render.render unmarkedSources doc.Tree)
                  (Fuaran.UI.Renderer.Server.Render.render plainSources doc.Tree)
                  "answer carrying none of the three renders byte-for-byte identically to today"

              // 3. A chart carrying an authored `ChartSpec.Annotations` appends dynamic `Marks` after it.
              let authoredRef =
                  ChartAnnotation.ReferenceLine(100.0, Some(TextSource.Literal "Target"))

              let chartWithAuthored =
                  Fuaran.chart
                      "c"
                      { Defaults.chart with
                          Kind = ChartKind.Line
                          Source = Binding.Query("trend", unbox, None)
                          XField = "day"
                          XScale = Some ChartXScale.Temporal
                          YFields = [ "north"; "south"; "east" ]
                          Annotations = Some [ authoredRef ] }

              let chartWithBothCompiled =
                  Fuaran.chart
                      "c"
                      { Defaults.chart with
                          Kind = ChartKind.Line
                          Source = Binding.Query("trend", unbox, None)
                          XField = "day"
                          XScale = Some ChartXScale.Temporal
                          YFields = [ "north"; "south"; "east" ]
                          Annotations = Some [ authoredRef; missingDayMark ] }

              Expect.equal
                  (Fuaran.UI.Renderer.Server.Render.render markedSources chartWithAuthored)
                  (Fuaran.UI.Renderer.Server.Render.render compiledSources chartWithBothCompiled)
                  "dynamic Marks append in order after authored ChartSpec.Annotations"
          }

          test
              "PageDocument.reResolve and reResolveAsync atomically replace rows, marks, notes and completeness and clear them on fresh complete answers or refusals" {
              let doc = decodeOk DisclosureCardFixtures.breakdownDisclosureStoredPageJson

              let partialFacts: Row list * string list =
                  [ Map.ofList [ "subject", cell "north"; "revenue", cell 120.0 ] ], [ "subject"; "revenue" ]

              let fullFacts: Row list * string list =
                  [ Map.ofList [ "subject", cell "north"; "revenue", cell 120.0 ]
                    Map.ofList [ "subject", cell "south"; "revenue", cell 80.0 ] ],
                  [ "subject"; "revenue" ]

              let mark =
                  ChartAnnotation.ReferenceLine(100.0, Some(TextSource.Literal "Withheld threshold"))

              let baseSources =
                  { BindingSources.empty with
                      ParameterDependents = PageDocument.parameterDependents doc }

              // Step 1: Initial incomplete answer with mark and note via `reResolve`.
              let out1 =
                  PageDocument.reResolve
                      rowsOf
                      evalPipeline
                      (fun _ _ ->
                          Ok
                              { Value = stored partialFacts
                                Schema = None
                                Complete = false
                                Marks = [ mark ]
                                Notes = [ "South withheld on day 1" ] })
                      (fun _ _ -> [])
                      doc
                      baseSources
                      [ { Name = "day"
                          Value = Some(JStr "2024-09-09") } ]

              let s1 = BindingSources.applyOutcomes baseSources out1
              let html1 = Fuaran.UI.Renderer.Server.Render.render s1 doc.Tree
              Expect.stringContains html1 "South withheld on day 1" "day 1 note shown"
              Expect.stringContains html1 "Withheld threshold" "day 1 mark drawn"
              Expect.isFalse (html1.Contains "GBP 120") "day 1 partial total GBP 120 withheld"
              Expect.equal s1.QueryResults.["sum-total"] (box Fuaran.Core.Cell.Null) "day 1 sum is Cell.Null"

              // Step 2: Re-resolve via `reResolveAsync` to a complete answer with no marks and no notes.
              let out2 =
                  PageDocument.reResolveAsync
                      rowsOf
                      evalPipeline
                      (fun _ _ -> async { return Ok(ResolvedSource.ofValue (stored fullFacts)) })
                      (fun _ _ -> [])
                      doc
                      s1
                      [ { Name = "day"
                          Value = Some(JStr "2024-09-10") } ]
                  |> Async.RunSynchronously

              let s2 = BindingSources.applyOutcomes s1 out2
              let html2 = Fuaran.UI.Renderer.Server.Render.render s2 doc.Tree
              Expect.isEmpty s2.SourceAccounts "day 2 complete answer cleared SourceAccounts"
              Expect.equal s2.QueryResults.["sum-total"] (box 200.0) "day 2 complete sum is 200"
              Expect.stringContains html2 "GBP 200" "day 2 complete total rendered"
              Expect.isFalse (html2.Contains "South withheld on day 1") "day 1 note did not outlive day 1 answer"
              Expect.isFalse (html2.Contains "Withheld threshold") "day 1 mark did not outlive day 1 answer"

              // Step 3: Re-resolve back to incomplete, then to a refusal via `reResolveAsync` -> clears account and refuses projections.
              let s3 = BindingSources.applyOutcomes s2 out1

              let out4 =
                  PageDocument.reResolveAsync
                      rowsOf
                      evalPipeline
                      (fun _ _ -> async { return Error "upstream unavailable" })
                      (fun _ _ -> [])
                      doc
                      s3
                      [ { Name = "day"
                          Value = Some(JStr "2024-09-11") } ]
                  |> Async.RunSynchronously

              let s4 = BindingSources.applyOutcomes s3 out4
              Expect.isEmpty s4.SourceAccounts "refusal cleared SourceAccounts so no mark/note/incomplete flag survives"
              Expect.isTrue (s4.QueryResults.["breakdown"] :? SourceRefusal) "source holds SourceRefusal"
              Expect.isTrue (s4.QueryResults.["notes-text"] :? SourceRefusal) "notes projection holds SourceRefusal"
              Expect.isTrue (s4.QueryResults.["is-complete"] :? SourceRefusal) "complete projection holds SourceRefusal"
          }

          test
              "FUARAN225 and codec rules refuse invalid notes and complete projections at decode, validation, signing and layer fold" {
              // Codec shape refusals: undeclared `node`, `negate: false`, unknown `notes` `output` (`"number"`).
              for label, badPayload, expectedCode in
                  [ "notes with node",
                    """{"kind":"notes","node":"store-breakdown","output":"text","source":"breakdown"}""",
                    DecodeCode.UndeclaredMember
                    "complete with node",
                    """{"kind":"complete","node":"store-breakdown","source":"breakdown"}""",
                    DecodeCode.UndeclaredMember
                    "complete with explicit negate false",
                    """{"kind":"complete","negate":false,"source":"breakdown"}""",
                    DecodeCode.OutOfRange
                    "notes with number output",
                    """{"kind":"notes","output":"number","source":"breakdown"}""",
                    DecodeCode.UnknownTag ] do
                  match PageDocument.decode (headlineAs badPayload) with
                  | Error(PageRefusal.Malformed e) -> Expect.equal e.Code expectedCode label
                  | other -> failtestf "%s: expected Malformed %A, got %A" label expectedCode other

              // FUARAN225: `notes` or `complete` reading another `projection` (`"change"`).
              for label, badPayload in
                  [ "notes over projection", """{"kind":"notes","output":"text","source":"change"}"""
                    "complete over projection", """{"kind":"complete","source":"change"}""" ] do
                  let doc = decodeOk (headlineAs badPayload)
                  Expect.equal (PageDocument.ruleDefects doc |> codesOf) [ "FUARAN225" ] label

                  match SignedPage.sign (sinkFor "page-key") doc with
                  | Error(PageSignRefusal.PageRulesBroken ds) ->
                      Expect.equal (codesOf ds) [ "FUARAN225" ] (label + ": sign refused")
                  | other -> failtestf "%s: expected PageRulesBroken FUARAN225, got %A" label other

              // Layer fold refuses introducing a `notes` projection over another projection with FUARAN225.
              let baseDoc = decodeOk projectionPage

              let badLayerJson =
                  """{"kind":"pageLayers","layers":[{"name":"team","ops":[{"$type":"SetRequest","key":"headline-total","request":{"kind":"projection","payload":{"kind":"notes","output":"text","source":"change"}}}],"principal":"team"}],"version":1}"""

              match Fuaran.UI.OpStream.Abstractions.PageLayers.decode badLayerJson with
              | Error e -> failtestf "layer decode failed: %A" e
              | Ok layers ->
                  match Fuaran.UI.OpStream.Abstractions.PageDocument.foldLayers layers baseDoc with
                  | Error(Fuaran.UI.OpStream.Abstractions.FoldRefusal.PageRulesBroken(Some "team", ds)) ->
                      Expect.equal (codesOf ds) [ "FUARAN225" ] "layer fold refuses FUARAN225"
                  | other -> failtestf "expected FoldRefusal.PageRulesBroken FUARAN225, got %A" other
          } ]

[<Tests>]
let corpusTests =
    testList
        "Phase 2522 - the page-document corpus family"
        [ test "the committed family is what the reference computes" {
              match Fuaran.Tests.CorpusRoot.tryFind () with
              | None -> () // a single-repo checkout: no corpus to compare against
              | Some root ->
                  let dir = Path.Combine(root, Vectors.FamilyDir)
                  let path = Path.Combine(dir, Vectors.FileName)
                  let manifestPath = Path.Combine(dir, "manifest.json")
                  let emitted = Vectors.emit ()

                  if Vectors.regenerating then
                      Directory.CreateDirectory dir |> ignore
                      File.WriteAllText(path, emitted)
                      File.WriteAllText(manifestPath, Vectors.manifest)
                  else
                      Expect.isTrue (File.Exists path) (sprintf "the corpus at %s holds no %s" root path)
                      Expect.equal (File.ReadAllText path) emitted "regenerate with FUARAN_REGEN=1"
                      Expect.equal (File.ReadAllText manifestPath) Vectors.manifest "the family manifest"
          }

          test "Phase 2570 - the signed pages verify under the .NET provider as the vectors expect" {
              match Fuaran.Tests.CorpusRoot.tryFind () with
              | None -> () // a single-repo checkout: no corpus to check
              | Some root ->
                  let path = Path.Combine(root, "attestation", SignedPageVectors.FileName)

                  let found =
                      if File.Exists path then
                          SignedPageVectors.problems (File.ReadAllText path)
                      else
                          [ sprintf "the corpus at %s holds no %s" root path ]

                  if Vectors.regenerating && not (List.isEmpty found) then
                      File.WriteAllText(path, SignedPageVectors.emitFresh ())
                      Expect.isEmpty (SignedPageVectors.problems (File.ReadAllText path)) "the re-signed vectors"
                  else
                      Expect.isEmpty found "re-sign with FUARAN_REGEN=1"
          } ]
