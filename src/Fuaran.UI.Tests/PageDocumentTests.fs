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

/// The reading of a stored result every host passes: the published one.
let private rowsOf = Fuaran.UI.Renderer.BindingResolver.resultRows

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
          "projection-page", projectionPage ]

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
          "projection-without-source", headlineAs """{"kind":"sum","node":"store-breakdown","of":{"field":"revenue"}}""" ]

    /// Documents decode accepts and the page rules refuse: (id, input).
    let rules =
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
              """{"from":{"field":"subject"},"kind":"difference","node":"store-breakdown","source":"breakdown","to":{"field":"region"}}""" ]

    /// Phase 3014 - documents the page-document validator mode (`validatePage`)
    /// passes whole: (id, input). The card's charts re-resolve on `range`, a
    /// state key no Filters chip declares (WIRE_FORMAT 32.1).
    let validates =
        [ "depends-on-names-a-state-key", presentationPage
          "projection-page", projectionPage ]

    let private rowsJson ((rows, columns): Row list * string list) : JVal =
        let cellJson (v: obj) =
            match v with
            | :? string as t -> JStr t
            | :? float as f -> JFloat f
            | other -> failwithf "an authored cell the vector cannot carry: %A" other

        JObj
            [ "columns", JArr(columns |> List.map JStr)
              "rows",
              JArr(
                  rows
                  |> List.map (fun r -> JObj(r |> Map.toList |> List.map (fun (k, v) -> k, cellJson v)))
              ) ]

    let private valueJson (v: obj) : JVal =
        let cellJson (c: obj) =
            match c with
            | :? string as t -> JStr t
            | :? float as f -> JFloat f
            | other -> failwithf "a projected cell the vector cannot carry: %A" other

        match v with
        | :? float as f -> JFloat f
        | :? (Row list) as rows ->
            JArr(
                rows
                |> List.map (fun r -> JObj(r |> Map.toList |> List.map (fun (k, c) -> k, cellJson c)))
            )
        | other -> failwithf "a projected value the vector cannot carry: %A" other

    let private outcomeJson (o: SourceOutcome) : JVal =
        match o with
        | Ok(key, v) -> JObj [ "key", JStr key; "value", valueJson v ]
        | Error r -> JObj [ "key", JStr r.Source; "refused", JStr r.Reason ]

    /// Phase 3014 - the projection page computed over resolved rows: (id, the
    /// sources the host resolved, by key).
    let projects =
        [ "the-card", [ "breakdown", breakdownRows; "comparison", comparisonRows ]
          "a-subject-twice",
          [ "comparison",
            (fst comparisonRows
             @ [ Map.ofList [ "subject", cell "north"; "2026-10-29", cell 80.0; "2026-10-30", cell 60.0 ] ],
             snd comparisonRows) ]
          "series-in-the-stated-column-order",
          [ "comparison", (fst comparisonRows, [ "subject"; "2026-10-30"; "2026-10-29" ]) ]
          "series-in-ordinal-order-when-no-columns-are-stated", [ "comparison", (fst comparisonRows, []) ]
          "a-non-number-in-a-summed-column",
          [ "breakdown",
            (fst breakdownRows
             @ [ Map.ofList [ "subject", cell "west"; "revenue", cell "n/a" ] ],
             []) ]
          "a-comparison-with-one-series",
          [ "comparison", ([ Map.ofList [ "subject", cell "north"; "2026-10-30", cell 1.0 ] ], []) ] ]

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
        "The page document (WIRE_FORMAT.md 32, Phase 2522). SELF-ENUMERATED (27.7): page-document/manifest.json names this file, so the directory is one corpus family, page-document. Emitted by the reference host (fuaran-dotnet: FUARAN_REGEN=1 over Fuaran.UI.Tests); the inputs are authored there and every answer is the reference's. accept: decode canonical with the host's page-document codec and re-encode it; the bytes must be equal (32.2). demanded is the canonical demanded document the host derives from it (32.4), treeHash and requestsHash its two content addresses and preimage the bytes a signature covers (32.5), each compared byte for byte. reject: decode input; the host must refuse it with expected (32.3: Malformed with the decode code and path, or Unbound with every defect in order). rules: decode input (it is accepted), run the page rules (32.6) and then the projection rules (32.10) and compare their findings with expectedDefects - a page rule as {code, nodeId, slot} in walk order, then a projection rule as {code, key, nodeId, source} or {code, key, nodeId, field} by projection key and, within one, in the order its columns are written. validate (Phase 3014): decode input and run the whole page-document validator mode, the ordinary walk included (32.6); it must find nothing - a source's dependsOn naming a state key is a page parameter there, not a dangling filter. project (Phase 3014): decode document, store each of sources (its rows, and the column order the source states) as that request's resolved result, and compute the page's projections over them (32.10); expected lists, by projection key, the value or the refusal of every projection whose source resolved - a sum a number, a distinct or a difference an array of rows. A host compares each key, value and the fact of a refusal; the refusal's text is the reference's wording. drift: verify document against a read-set signed over signedDemanded; the host must refuse it as drift, its excess and shortfall the canonical demanded documents given (32.5). applyAccept: apply ops in order to document through the host's page-aware apply; the result must be expected, byte for byte (32.9). applyReject: the same apply must refuse with expected - PageInvalid with every breach, OpRefused with the op's index and the apply engine's code, or RulesBroken with the op's index and every breach, each breach {code, key?, nodeId?, slot?} with the page rules in walk order and then the binding rule - and leave the document unchanged (32.9)."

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
            |> List.map (fun (id, sources) ->
                let doc = decodeOk projectionPage
                let results = sources |> List.map (fun (k, rows) -> k, stored rows) |> Map.ofList

                JObj
                    [ "id", JStr id
                      "document", JStr(PageDocument.encode doc)
                      "sources", JObj(sources |> List.map (fun (k, rows) -> k, rowsJson rows))
                      "expected", JArr(PageDocument.project rowsOf doc results |> List.map outcomeJson) ])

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

              let outcomes = PageDocument.project rowsOf doc results
              let total, legend, changes = compiledCard ()

              let value key =
                  outcomes
                  |> List.pick (function
                      | Ok(k, v) when k = key -> Some v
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

              let fromProjections = render (outcomes |> List.choose Result.toOption)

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
                          | "breakdown" ->
                              Ok
                                  { Value = stored breakdownRows
                                    Schema = None }
                          | "comparison" ->
                              Ok
                                  { Value = stored comparisonRows
                                    Schema = None }
                          | other -> failtestf "the host was asked for %s" other

              let range =
                  [ { Name = "range"
                      Value = Some(JStr "7d") } ]

              let keyOf (o: SourceOutcome) =
                  match o with
                  | Ok(k, _) -> k
                  | Error r -> r.Source

              let outcomes =
                  PageDocument.reResolve rowsOf (resolve None) (fun _ _ -> []) doc sources range

              Expect.equal
                  (outcomes |> List.map keyOf)
                  [ "breakdown"; "comparison"; "change"; "headline-total"; "stores" ]
                  "the requests asked, then their projections computed"

              Expect.all outcomes Result.isOk "all resolved"

              let refused =
                  PageDocument.reResolve rowsOf (resolve (Some "comparison")) (fun _ _ -> []) doc sources range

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
                  PageDocument.project rowsOf doc (Map.ofList [ "comparison", stored oneSeries ])
                  |> List.find (fun o ->
                      match o with
                      | Error r -> r.Source = "change"
                      | Ok(k, _) -> k = "change")
              with
              | Error r -> Expect.stringContains r.Reason "series 1" "named"
              | Ok v -> failtestf "computed %A" v
          } ]

[<Tests>]
let resultRowsTests =
    testList
        "Phase 3236 - a stored result read as rows"
        [ test "every source the projection vectors carry reads back as its rows and the order the chart draws" {
              for id, sources in Vectors.projects do
                  for key, (rows, columns) in sources do
                      let result = stored (rows, columns)
                      let at = sprintf "%s / %s" id key

                      match rowsOf result with
                      | Error reason -> failtestf "%s: refused: %s" at reason
                      | Ok(read, order) ->
                          Expect.equal read rows (at + ": the rows, in source order")
                          Expect.equal order columns (at + ": the stated column order")

                          // The chart lowering's own reading of the same result.
                          let drawn = unbox<Row seq> result

                          Expect.equal
                              (ChartSeries.derivedIn order "subject" read)
                              (Charts.derivedSeriesFields "subject" drawn)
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
                  PageDocument.project rowsOf (decodeOk projectionPage) (Map.ofList [ "breakdown", cell 42.0 ])

              match outcomes with
              | [ Error r ] ->
                  Expect.equal r.Source "headline-total" "the projection over it"
                  Expect.stringContains r.Reason "'breakdown' does not read as rows" "names the source"
              | other -> failtestf "computed %A" other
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
