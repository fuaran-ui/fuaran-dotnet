namespace Fuaran.UI

open Fuaran.Core
open Fuaran.UI.Types

// ============================================================================
//  The page document (Phase 2522, WIRE_FORMAT §32).
//
//  A page a user reshapes at run time is data a host stores, verifies and
//  renders without compiling anything. The tree alone is not that data: a
//  `Binding.Query` names a source by string, and nothing in the tree says what
//  the source IS. The page document is the tree with the rest of the answer
//  beside it — a sidecar of requests keyed by string, each a request kind and
//  its canonical JSON payload, and the provenance a reader needs to say where
//  the page came from.
//
//  ── The binding rule ─────────────────────────────────────────────────────────
//  Every `Binding.Query` in the tree names a key of the sidecar, and every key
//  of the sidecar is named by some `Binding.Query`. Both directions are refused
//  at decode (`PageDocumentDefect`): a query naming no request is a source the
//  host cannot resolve and the read-set cannot describe; a request no query
//  names is reach the page claims and never uses. The second rule a page's
//  safety rests on — a data-bearing node names a request, and carries no inline
//  rows — is the validator's page-document mode (`PreEmitValidate.validatePage`,
//  FUARAN166 / FUARAN167), because it is a judgement over the tree's slots
//  rather than over the document's shape. Both rules hold on the apply path too
//  (Phase 2552, WIRE_FORMAT §32.9): `Apply.PageDocument.applyOps` in
//  `Fuaran.UI.Ops`, where the op type and its engine live, re-runs them after
//  every op and refuses the op that breaks one.
//
//  ── Request kinds are the host's ─────────────────────────────────────────────
//  The language tier does not know what a request means. It carries each one as
//  a kind and a canonical JSON payload, and it READS exactly the fields the two
//  declared kinds name (`PageRequest.reach`): `presentation` and `pipeline` each
//  declare a `tableId` and its `metrics`; a presentation request may declare a
//  `subjectLevel`; a pipeline request declares its `pipeline`, whose step verbs
//  the demanded projection lists. Every other member of a payload is opaque, and
//  a request of any other kind is carried and named, never read.
//
//  ── Codec discipline ─────────────────────────────────────────────────────────
//  One version, every undeclared member refused, total over its input. The tree
//  rides inside in its own canonical form and is decoded by the tier's
//  structural decoder; the document is written under `Rendering.CrossHost`, so
//  its bytes are the same on every host. FSharp.Core + `Fuaran.Core` +
//  `Fuaran.Compute`; Fable-clean.
// ============================================================================

/// One request in a page's sidecar: what kind it is, its payload, and the page
/// parameters a change of which re-resolves it.
type PageRequest =
    {
        /// The request kind. `presentation` and `pipeline` are declared
        /// (`PageRequestKind`); any other kind is the host's alone.
        Kind: string
        /// The request as its kind writes it, carried verbatim as canonical JSON.
        Payload: JVal
        /// The page parameters (state keys and filter names) the request reads:
        /// a change of one re-resolves it. Written sorted; no name twice.
        DependsOn: string list
    }

/// Where a page document came from. Carried for a reader; the signature over a
/// page does not cover it (WIRE_FORMAT §32.5).
type PageProvenance =
    {
        /// What the document was seeded from, as its author names it, when it was.
        SeededFrom: string option
        /// The head of the op stream each layer the document folds stood at, by
        /// layer name.
        OpsHeads: Map<string, string>
        /// The principal that wrote the document, as the writing host names it.
        Author: string
        /// When it was written: `YYYY-MM-DDTHH:MM:SSZ`, UTC.
        At: string
    }

/// A stored page: the tree, the requests its sources name, and its provenance.
type PageDocument =
    {
        /// The page's tree. Every `Binding.Query` in it names a key of `Requests`.
        Tree: Node<obj>
        /// The requests the tree's sources name, by key.
        Requests: Map<string, PageRequest>
        Provenance: PageProvenance
    }

/// A page document whose sources and sidecar disagree.
[<RequireQualifiedAccess>]
type PageDocumentDefect =
    /// A `Binding.Query` read by `nodeId` names `key`, which the sidecar does
    /// not hold.
    | DanglingRequestKey of nodeId: string * key: string
    /// The sidecar holds `key`, and no `Binding.Query` in the tree names it.
    | UnnamedRequest of key: string

/// Why a page document was refused.
[<RequireQualifiedAccess>]
type PageRefusal =
    /// The document is not the declared shape: Core's decode refusal, its path
    /// from the document root.
    | Malformed of DecodeError
    /// The document is the declared shape, and its sources and sidecar
    /// disagree: every disagreement, in tree order and then key order.
    | Unbound of PageDocumentDefect list

/// What a request of a declared kind reads, by the fields its kind declares.
type RequestReach =
    {
        /// The table the request reads.
        Table: string
        /// The table's metrics it reads.
        Metrics: string list
        /// The subject levels it reads at.
        Levels: string list
        /// The pipeline verbs it runs, in step order.
        Verbs: string list
    }

/// The request kinds whose fields the language tier reads.
[<RequireQualifiedAccess>]
module PageRequestKind =

    /// A presentation request: `tableId`, `metrics`, optionally `subjectLevel`.
    [<Literal>]
    let Presentation = "presentation"

    /// A pipeline request: `tableId`, `metrics` and `pipeline`.
    [<Literal>]
    let Pipeline = "pipeline"

    /// A projection (Phase 3014, WIRE_FORMAT §32.10): a value derived from
    /// another request's rows, which the language tier computes and no host is
    /// asked for. Its payload is closed: `kind` (`sum`, `distinct` or
    /// `difference`), `source`, `node`, and the columns its kind reads.
    [<Literal>]
    let Projection = "projection"

[<RequireQualifiedAccess>]
module PageRequest =

    let private nonEmpty: Decoder<string> =
        Decoder.str
        |> Decoder.andThen (fun s ->
            if s = "" then
                Error(RootDecodeCode.OutOfRange, "a non-empty string", "\"\"")
            else
                Ok s)

    /// A list of non-empty strings, none twice.
    let internal names (atLeastOne: bool) : Decoder<string list> =
        Decoder.list nonEmpty
        |> Decoder.andThen (fun xs ->
            if atLeastOne && List.isEmpty xs then
                Error(RootDecodeCode.OutOfRange, "at least one name", "an empty array")
            else
                match xs |> List.countBy id |> List.tryFind (fun (_, n) -> n > 1) with
                | Some(x, _) -> Error(RootDecodeCode.OutOfRange, "each name once", "'" + x + "' twice")
                | None -> Ok xs)

    let internal nonEmptyString = nonEmpty

    let private pipelineSteps (siteName: string) (requireNonEmpty: bool) : Decoder<Fuaran.Compute.Transform list> =
        Decoder.json
        |> Decoder.andThen (fun j ->
            match j with
            | JArr _ ->
                match HostPrelude.WireInt64.site siteName j with
                | Some site ->
                    Error(
                        RootDecodeCode.OutOfRange,
                        HostPrelude.WireInt64.expected,
                        HostPrelude.WireInt64.refusal site
                    )
                | None ->
                    match Fuaran.Compute.DataFrameCodec.decodePipelineJson j with
                    | Ok [] when requireNonEmpty ->
                        Error(RootDecodeCode.OutOfRange, "at least one Transform step", "an empty array")
                    | Ok steps -> Ok steps
                    | Error e ->
                        Error(
                            RootDecodeCode.OutOfRange,
                            "a pipeline the reference evaluator reads",
                            ColumnCodec.errorString (HostPrelude.WireInt64.ofCoreError e)
                        )
            | _ -> Error(RootDecodeCode.WrongKind, "an array", "a non-array"))

    let private pipelineVerbs: Decoder<string list> =
        pipelineSteps "pipeline" false
        |> Decoder.map (List.map ProjectionPipeline.verbOf)

    let private presentation: Decoder<RequestReach> =
        fun el ->
            Decoder.field "tableId" nonEmpty el
            |> Result.bind (fun table ->
                Decoder.field "metrics" (names true) el
                |> Result.bind (fun metrics ->
                    Decoder.optField "subjectLevel" nonEmpty el
                    |> Result.map (fun level ->
                        { Table = table
                          Metrics = metrics
                          Levels = Option.toList level
                          Verbs = [] })))

    let private pipeline: Decoder<RequestReach> =
        fun el ->
            Decoder.field "tableId" nonEmpty el
            |> Result.bind (fun table ->
                Decoder.field "metrics" (names true) el
                |> Result.bind (fun metrics ->
                    Decoder.field "pipeline" pipelineVerbs el
                    |> Result.map (fun verbs ->
                        { Table = table
                          Metrics = metrics
                          Levels = []
                          Verbs = verbs })))

    /// One column a projection reads: exactly one of `field` (a non-empty
    /// string) and `series` (a non-negative integer).
    let private operand: Decoder<ProjectionOperand> =
        Decoder.closed [ "field"; "series" ] (fun el ->
            Decoder.obj el
            |> Result.bind (fun members ->
                match members |> List.map fst with
                | [ "field" ] -> Decoder.field "field" nonEmpty el |> Result.map ProjectionOperand.Field
                | [ "series" ] ->
                    Decoder.field "series" (Decoder.intRange 0 System.Int32.MaxValue) el
                    |> Result.map ProjectionOperand.Series
                | names ->
                    Error(
                        DecodeError.make
                            DecodeCode.OutOfRange
                            "exactly one of 'field' and 'series'"
                            (match names with
                             | [] -> "neither"
                             | _ -> "both")
                    )))

    /// Optional boolean flag (`difference.relative`, `complete.negate`) that is
    /// `true` when written and omitted when `false`.
    let private trueOrOmitted: Decoder<bool> =
        Decoder.bool
        |> Decoder.andThen (fun b ->
            if b then
                Ok true
            else
                Error(RootDecodeCode.OutOfRange, "true, or the member omitted", "false"))

    let private projectionOutput: Decoder<ProjectionOutput> =
        Decoder.str
        |> Decoder.andThen (fun s ->
            match s with
            | "table" -> Ok ProjectionOutput.Table
            | "number" -> Ok ProjectionOutput.Number
            | "text" -> Ok ProjectionOutput.Text
            | other -> Error(RootDecodeCode.UnknownTag, "one of 'table', 'number', 'text'", "'" + other + "'"))

    let private notesOutput: Decoder<NotesOutput> =
        Decoder.str
        |> Decoder.andThen (fun s ->
            match s with
            | "table" -> Ok NotesOutput.Table
            | "text" -> Ok NotesOutput.Text
            | "boolean" -> Ok NotesOutput.Boolean
            | other -> Error(RootDecodeCode.UnknownTag, "one of 'table', 'text', 'boolean'", "'" + other + "'"))

    let private grounded (kind: Decoder<ProjectionKind>) : Decoder<PageProjection> =
        fun el ->
            Decoder.field "source" nonEmpty el
            |> Result.bind (fun source ->
                Decoder.field "node" nonEmpty el
                |> Result.bind (fun node ->
                    kind el
                    |> Result.map (fun k ->
                        { Source = source
                          Node = Some node
                          Kind = k })))

    let private projectionPayload: Decoder<PageProjection> =
        Decoder.kindDispatch
            [ "sum",
              Decoder.closed
                  [ "kind"; "node"; "of"; "source" ]
                  (grounded (Decoder.field "of" operand |> Decoder.map ProjectionKind.Sum))
              "distinct",
              Decoder.closed
                  [ "kind"; "node"; "of"; "source" ]
                  (grounded (Decoder.field "of" operand |> Decoder.map ProjectionKind.Distinct))
              "difference",
              Decoder.closed
                  [ "from"; "kind"; "node"; "relative"; "source"; "to" ]
                  (grounded (fun el ->
                      Decoder.field "from" operand el
                      |> Result.bind (fun from ->
                          Decoder.field "to" operand el
                          |> Result.bind (fun toward ->
                              Decoder.fieldOr "relative" false trueOrOmitted el
                              |> Result.map (fun r -> ProjectionKind.Difference(from, toward, r))))))
              "pipeline",
              Decoder.closed [ "kind"; "output"; "source"; "steps" ] (fun el ->
                  Decoder.field "source" nonEmpty el
                  |> Result.bind (fun source ->
                      Decoder.field "steps" (pipelineSteps "steps" true) el
                      |> Result.bind (fun steps ->
                          Decoder.field "output" projectionOutput el
                          |> Result.map (fun output ->
                              { Source = source
                                Node = None
                                Kind = ProjectionKind.Pipeline(steps, output) }))))
              "notes",
              Decoder.closed [ "kind"; "output"; "source" ] (fun el ->
                  Decoder.field "source" nonEmpty el
                  |> Result.bind (fun source ->
                      Decoder.field "output" notesOutput el
                      |> Result.map (fun output ->
                          { Source = source
                            Node = None
                            Kind = ProjectionKind.Notes output })))
              "complete",
              Decoder.closed [ "kind"; "negate"; "source" ] (fun el ->
                  Decoder.field "source" nonEmpty el
                  |> Result.bind (fun source ->
                      Decoder.fieldOr "negate" false trueOrOmitted el
                      |> Result.map (fun negate ->
                          { Source = source
                            Node = None
                            Kind = ProjectionKind.Complete negate }))) ]

    /// The projection a request of kind `projection` states (Phase 3014):
    /// `Ok None` for a request of any other kind; a refusal, its path from the
    /// payload, when the payload is not a projection's closed shape.
    let projection (request: PageRequest) : Result<PageProjection option, DecodeError> =
        if request.Kind = PageRequestKind.Projection then
            projectionPayload request.Payload |> Result.map Some
        else
            Ok None

    /// What a request reads, by the fields its kind declares: `Ok None` for a
    /// kind the language tier does not declare, whose payload is opaque, and for
    /// a projection, which reads nothing its source does not; a refusal (its
    /// path from the payload) when a declared kind's field is absent or
    /// ill-formed. Members a kind does not declare are never read.
    let reach (request: PageRequest) : Result<RequestReach option, DecodeError> =
        match request.Kind with
        | PageRequestKind.Presentation -> presentation request.Payload |> Result.map Some
        | PageRequestKind.Pipeline -> pipeline request.Payload |> Result.map Some
        | PageRequestKind.Projection -> projection request |> Result.map (fun _ -> None)
        | _ -> Ok None

    /// Every reason a request is not one the codec reads back, its path from the
    /// request: a declared kind's payload (`reach`), then a projection carrying
    /// `dependsOn` — it re-resolves with its source, never on a parameter of its
    /// own, so a host is never asked for it.
    let check (request: PageRequest) : Result<unit, DecodeError> =
        reach request
        |> Result.mapError (DecodeError.under (PathSegment.Key "payload"))
        |> Result.bind (fun _ ->
            if
                request.Kind = PageRequestKind.Projection
                && not (List.isEmpty request.DependsOn)
            then
                Error(
                    DecodeError.under
                        (PathSegment.Key "dependsOn")
                        (DecodeError.make
                            DecodeCode.OutOfRange
                            "no dependsOn: a projection re-resolves with its source"
                            "a parameter list")
                )
            else
                Ok())

/// The series a chart reads from its rows when its `yFields` is empty (Phase
/// 2568, Phase 2976). The rule lives here, below the chart lowering that draws
/// the series and the page projection that addresses them by position (Phase
/// 3014), so the two read one rule and cannot disagree about which series is
/// first.
[<RequireQualifiedAccess>]
module ChartSeries =

    /// The numeric columns of `rows` other than `xField`, in `columns`' order and
    /// then Ordinal.
    ///
    /// `columns` is the column order the rows' source states. A listed column
    /// that is a series takes its place in that order (a name listed twice, its
    /// first); a listed name that is not a series — the x column, a text column,
    /// a column no row holds — is skipped, never an error; a series the list
    /// omits follows the listed ones, Ordinal. An empty list is the Ordinal order.
    let derivedIn (columns: string list) (xField: string) (rows: Row seq) : string list =
        let numeric, disqualified =
            rows
            |> Seq.fold
                (fun (numeric: Set<string>, disqualified: Set<string>) (row: Row) ->
                    row
                    |> Map.fold
                        (fun (numeric: Set<string>, disqualified: Set<string>) column _ ->
                            if column = xField then
                                numeric, disqualified
                            else
                                match HostPrelude.RowProjection.value row column with
                                | CellValue.Numeric _
                                | CellValue.Decimal _ -> Set.add column numeric, disqualified
                                | CellValue.Empty -> numeric, disqualified
                                | _ -> numeric, Set.add column disqualified)
                        (numeric, disqualified))
                (Set.empty, Set.empty)

        let series = Set.difference numeric disqualified

        let listed =
            columns |> List.filter (fun c -> Set.contains c series) |> List.distinct

        let rest =
            Set.difference series (Set.ofList listed)
            |> Set.toList
            |> List.sortWith (fun a b -> System.String.CompareOrdinal(a, b))

        listed @ rest

/// What the language tier computes for a page projection (Phase 3014, Phase
/// 3368, WIRE_FORMAT §32.10), from the rows its source resolved to.
[<RequireQualifiedAccess; CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module PageProjection =

    /// The `Transform` step `$type` verbs a projection runs (`[]` for `sum`,
    /// `distinct` and `difference`; the steps' verbs for `pipeline`), included
    /// in `DemandedPage.Verbs` (WIRE_FORMAT §32.4).
    let verbs (projection: PageProjection) : string list =
        match projection.Kind with
        | ProjectionKind.Pipeline(steps, _) -> steps |> List.map ProjectionPipeline.verbOf
        | ProjectionKind.Sum _
        | ProjectionKind.Distinct _
        | ProjectionKind.Difference _
        | ProjectionKind.Notes _
        | ProjectionKind.Complete _ -> []

    /// A cell read as a number: `None` when it is empty, a refusal naming the
    /// column and the row when it holds anything but a number.
    let private number (row: Row) (index: int) (column: string) : Result<float option, string> =
        match HostPrelude.RowProjection.value row column with
        | CellValue.Numeric f -> Ok(Some f)
        | CellValue.Decimal text ->
            match DecimalText.tryToFloat text with
            | Some f -> Ok(Some f)
            | None -> Error(sprintf "column '%s' holds a decimal outside the float range at row %d" column index)
        | CellValue.Empty -> Ok None
        | _ -> Error(sprintf "column '%s' holds a value that is not a number at row %d" column index)

    let private collect (results: Result<'T, string> list) : Result<'T list, string> =
        List.foldBack
            (fun r acc ->
                match r, acc with
                | Ok x, Ok xs -> Ok(x :: xs)
                | Error e, _ -> Error e
                | _, Error e -> Error e)
            results
            (Ok [])

    let private pipelineInputSchema: Field list =
        [ Field.create "x" StringType
          Field.create "series" StringType
          Field.create "position" IntType
          Field.create "value" FloatType ]

    let private axisCell (row: Row) (column: string) : Cell =
        match HostPrelude.RowProjection.value row column with
        | CellValue.Empty -> Cell.Null
        | CellValue.Text s
        | CellValue.Decimal s -> Cell.Str s
        | CellValue.Numeric f ->
            let whole = System.Math.Truncate f

            if f = whole && abs f <= 9007199254740991.0 then
                Cell.Str(string (int64 whole))
            else
                Cell.Str(string f)
        | CellValue.Bool b -> Cell.Str(if b then "true" else "false")
        | CellValue.Date d -> Cell.Str(d.ToString("O", System.Globalization.CultureInfo.InvariantCulture))

    let private classifyPipelineColumns
        (columns: string list)
        (rows: Row list)
        : Result<string option * string list, string> =
        let hasNumeric (col: string) =
            rows
            |> List.exists (fun r ->
                match HostPrelude.RowProjection.value r col with
                | CellValue.Numeric _
                | CellValue.Decimal _ -> true
                | _ -> false)

        let hasNonNumeric (col: string) =
            rows
            |> List.exists (fun r ->
                match HostPrelude.RowProjection.value r col with
                | CellValue.Empty
                | CellValue.Numeric _
                | CellValue.Decimal _ -> false
                | _ -> true)

        match columns |> List.distinct with
        | first :: (_ :: _ as rest) ->
            if hasNumeric first && not (hasNonNumeric first) then
                Ok(None, first :: rest)
            else
                Ok(Some first, rest)
        | [ only ] ->
            if hasNonNumeric only && not (hasNumeric only) then
                Ok(Some only, [])
            else
                Ok(None, [ only ])
        | [] ->
            let allCols =
                rows
                |> List.collect (Map.toList >> List.map fst)
                |> List.distinct
                |> List.sortWith (fun a b -> System.String.CompareOrdinal(a, b))

            let pureNonNumeric =
                allCols |> List.filter (fun c -> hasNonNumeric c && not (hasNumeric c))

            match pureNonNumeric with
            | [] -> Ok(None, allCols)
            | [ xCol ] -> Ok(Some xCol, allCols |> List.filter ((<>) xCol))
            | many ->
                Error(
                    sprintf
                        "source holds %d non-numeric columns (%s); state column order or project a single category or time column"
                        many.Length
                        (String.concat ", " many)
                )

    let private checkPipelineBudget (inputRows: int64) (steps: int) : Result<unit, string> =
        let marker = "Transform evaluation budget exceeded"

        if steps > ProjectionPipeline.MaxSteps then
            Error(sprintf "%s: pipeline steps %d exceeds the limit of %d" marker steps ProjectionPipeline.MaxSteps)
        elif inputRows > int64 ProjectionPipeline.MaxRows then
            Error(sprintf "%s: input rows %d exceeds the limit of %d" marker inputRows ProjectionPipeline.MaxRows)
        elif inputRows * int64 steps > int64 ProjectionPipeline.MaxRowSteps then
            Error(
                sprintf
                    "%s: %d input rows through %d pipeline steps is %d row-steps, over the limit of %d"
                    marker
                    inputRows
                    steps
                    (inputRows * int64 steps)
                    ProjectionPipeline.MaxRowSteps
            )
        else
            Ok()

    let private buildColumn (name: string) (ty: ColumnType) (cells: Cell list) : Result<Column, string> =
        Column.ofCells name ty cells |> Result.mapError ColumnCodec.errorString

    let private inputTable (stepsCount: int) (columns: string list) (rows: Row list) : Result<Table, string> =
        classifyPipelineColumns columns rows
        |> Result.bind (fun (xCol, seriesCols) ->
            let perRow =
                if List.isEmpty seriesCols then
                    (if xCol.IsSome then 1 else 0)
                else
                    seriesCols.Length

            let unpivotedCount = int64 rows.Length * int64 perRow

            checkPipelineBudget unpivotedCount stepsCount
            |> Result.bind (fun () ->
                let xs = ResizeArray<Cell>()
                let ss = ResizeArray<Cell>()
                let ps = ResizeArray<Cell>()
                let vs = ResizeArray<Cell>()
                let mutable firstErr: string option = None

                let mutable rowIdx = 0

                for row in rows do
                    if firstErr.IsNone then
                        let xVal =
                            match xCol with
                            | Some col -> axisCell row col
                            | None -> Cell.Null

                        if List.isEmpty seriesCols then
                            if xCol.IsSome then
                                xs.Add xVal
                                ss.Add Cell.Null
                                ps.Add Cell.Null
                                vs.Add Cell.Null
                        else
                            let mutable pos = 0

                            for seriesName in seriesCols do
                                if firstErr.IsNone then
                                    match number row rowIdx seriesName with
                                    | Ok numOpt ->
                                        xs.Add xVal
                                        ss.Add(Cell.Str seriesName)
                                        ps.Add(Cell.Int pos)

                                        vs.Add(
                                            match numOpt with
                                            | Some f -> Cell.Float f
                                            | None -> Cell.Null
                                        )
                                    | Error e -> firstErr <- Some e

                                pos <- pos + 1

                    rowIdx <- rowIdx + 1

                match firstErr with
                | Some e -> Error e
                | None ->
                    buildColumn "x" StringType (List.ofSeq xs)
                    |> Result.bind (fun cx ->
                        buildColumn "series" StringType (List.ofSeq ss)
                        |> Result.bind (fun cs ->
                            buildColumn "position" IntType (List.ofSeq ps)
                            |> Result.bind (fun cp ->
                                buildColumn "value" FloatType (List.ofSeq vs)
                                |> Result.map (fun cv ->
                                    { Schema = pipelineInputSchema
                                      Columns = [ cx; cs; cp; cv ] }))))))

    let private cellToRowEntry (c: Cell) : obj option =
        match c with
        | Cell.Null -> None
        | Cell.Int i -> Some(Unchecked.nonNull (box i))
        | Cell.Float f -> Some(Unchecked.nonNull (box f))
        | Cell.Bool b -> Some(Unchecked.nonNull (box b))
        | Cell.Str s
        | Cell.Date s
        | Cell.Timestamp s -> Some(Unchecked.nonNull (box s))
        | Cell.Decimal s -> Some(Unchecked.nonNull (box ({ Text = s }: HostPrelude.DecimalCell)))
        | Cell.Int64 i -> Some(Unchecked.nonNull (box ({ Text = string i }: HostPrelude.DecimalCell)))

    let private tableToRows (table: Table) : Row list =
        let names = Table.columnNames table
        let rowCount = Table.rowCount table
        let cols = names |> List.map (fun n -> n, Table.tryColumn n table)

        [ for i in 0 .. rowCount - 1 ->
              cols
              |> List.choose (fun (n, colOpt) ->
                  let cell =
                      match colOpt with
                      | Some c -> Column.cell i c
                      | None -> Cell.Null

                  cellToRowEntry cell |> Option.map (fun v -> n, v))
              |> Map.ofList ]

    let private cellKindName (c: Cell) : string =
        match c with
        | Cell.Null -> "null"
        | Cell.Int _ -> "int"
        | Cell.Float _ -> "float"
        | Cell.Bool _ -> "bool"
        | Cell.Str _ -> "string"
        | Cell.Date _ -> "date"
        | Cell.Timestamp _ -> "timestamp"
        | Cell.Decimal _ -> "decimal"
        | Cell.Int64 _ -> "int64"

    /// Evaluate a `pipeline` page projection (Phase 3368, WIRE_FORMAT §32.10)
    /// over `source`'s resolved `(rows, columns)` using the caller-supplied
    /// `evaluate` (`Derivation.PipelineEvaluator`), read through no chart.
    let evaluatePipeline
        (evaluate: Derivation.PipelineEvaluator)
        (key: string)
        (columns: string list)
        (rows: Row list)
        (steps: Fuaran.Compute.Transform list)
        (output: ProjectionOutput)
        : Result<obj, string> =
        let disallowed =
            steps
            |> List.tryPick (fun s ->
                let v = ProjectionPipeline.verbOf s

                if Set.contains v ProjectionPipeline.admittedVerbs then
                    None
                else
                    Some v)

        match disallowed with
        | Some verb ->
            Error(
                sprintf
                    "pipeline projection '%s' runs disallowed step '%s' (admitted: define, derive, distinct, filter, groupBy, limit, pivot, project, sort, unpivot, window)"
                    key
                    verb
            )
        | None ->
            inputTable steps.Length columns rows
            |> Result.bind (fun input -> evaluate Derivation.noResolve Map.empty steps input)
            |> Result.bind (fun result ->
                match output with
                | ProjectionOutput.Table -> Ok(Unchecked.nonNull (box (tableToRows result)))
                | ProjectionOutput.Number ->
                    let rowCount = Table.rowCount result
                    let names = Table.columnNames result

                    if rowCount = 0 then
                        Ok(Unchecked.nonNull (box Cell.Null))
                    elif rowCount = 1 && names.Length = 1 then
                        let cell =
                            Table.tryColumn names.[0] result
                            |> Option.map (Column.cell 0)
                            |> Option.defaultValue Cell.Null

                        match cell with
                        | Cell.Null -> Ok(Unchecked.nonNull (box Cell.Null))
                        | Cell.Float f when System.Double.IsNaN f || System.Double.IsInfinity f ->
                            Error(sprintf "pipeline projection '%s' (number) produced a non-finite float" key)
                        | Cell.Float f -> Ok(Unchecked.nonNull (box f))
                        | Cell.Int i -> Ok(Unchecked.nonNull (box (float i)))
                        | Cell.Decimal s ->
                            match DecimalText.tryToFloat s with
                            | Some f -> Ok(Unchecked.nonNull (box f))
                            | None ->
                                Error(
                                    sprintf
                                        "pipeline projection '%s' (number) produced decimal '%s' outside the float range"
                                        key
                                        s
                                )
                        | other ->
                            Error(
                                sprintf
                                    "pipeline projection '%s' (number) produced a %s cell; expected a number"
                                    key
                                    (cellKindName other)
                            )
                    else
                        Error(
                            sprintf
                                "pipeline projection '%s' (number) yielded %d rows x %d columns; expected 1 row x 1 column (or 0 rows)"
                                key
                                rowCount
                                names.Length
                        )
                | ProjectionOutput.Text ->
                    let rowCount = Table.rowCount result
                    let names = Table.columnNames result

                    if rowCount = 0 then
                        Ok(Unchecked.nonNull (box Cell.Null))
                    elif rowCount = 1 && names.Length = 1 then
                        let cell =
                            Table.tryColumn names.[0] result
                            |> Option.map (Column.cell 0)
                            |> Option.defaultValue Cell.Null

                        match cell with
                        | Cell.Null -> Ok(Unchecked.nonNull (box Cell.Null))
                        | Cell.Str s
                        | Cell.Date s
                        | Cell.Timestamp s -> Ok(Unchecked.nonNull (box s))
                        | other ->
                            Error(
                                sprintf
                                    "pipeline projection '%s' (text) produced a %s cell; cast it to string in the pipeline"
                                    key
                                    (cellKindName other)
                            )
                    else
                        Error(
                            sprintf
                                "pipeline projection '%s' (text) yielded %d rows x %d columns; expected 1 row x 1 column (or 0 rows)"
                                key
                                rowCount
                                names.Length
                        ))

    /// The value of a chart-grounded projection `key` (`sum`, `distinct` or
    /// `difference`) over `rows`, which chart `chart` draws; `columns` is the
    /// column order the rows' source states (`[]` when it states none), which
    /// orders the series a chart reads from its rows.
    ///
    /// - `sum` — a float: the total of the column's numbers, empty cells
    ///   skipped (an empty column totals `0`).
    /// - `distinct` — rows of one member, the column: each value once, in the
    ///   order the rows first hold it; empty cells skipped.
    /// - `difference` — one row per source row holding a number in both
    ///   columns, in source order: the chart's `xField`, the two columns, and
    ///   `key` holding `to - from` (`relative`: that divided by `from`, and absent
    ///   where `from` is zero). A row missing either number is left out.
    ///
    /// A refusal names the cause: a series position past the series the chart
    /// draws, or a non-number where a number is read.
    let evaluate
        (key: string)
        (chart: ChartSpec<'Msg>)
        (columns: string list)
        (rows: Row list)
        (projection: PageProjection)
        : Result<obj, string> =
        let column (operand: ProjectionOperand) : Result<string, string> =
            match operand with
            | ProjectionOperand.Field name -> Ok name
            | ProjectionOperand.Series index ->
                let series =
                    if ChartColumns.isDerived chart then
                        ChartSeries.derivedIn columns chart.XField rows
                    else
                        ChartColumns.series chart

                match List.tryItem index series with
                | Some name -> Ok name
                | None -> Error(sprintf "the chart draws %d series, and series %d is not one" series.Length index)

        let numbers (name: string) =
            rows |> List.mapi (fun i row -> number row i name) |> collect

        match projection.Kind with
        | ProjectionKind.Sum operand ->
            column operand
            |> Result.bind numbers
            |> Result.map (fun xs -> (xs |> List.sumBy (Option.defaultValue 0.0)) :> obj)
        | ProjectionKind.Distinct operand ->
            column operand
            |> Result.map (fun name ->
                rows
                |> List.choose (fun row ->
                    match HostPrelude.RowProjection.value row name with
                    | CellValue.Empty -> None
                    | value -> Some(value, row.[name]))
                |> List.distinctBy fst
                |> List.map (fun (_, raw) -> Map.ofList [ name, raw ]: Row)
                :> obj)
        | ProjectionKind.Difference(from, toward, relative) ->
            column from
            |> Result.bind (fun fromName ->
                column toward
                |> Result.bind (fun towardName ->
                    numbers fromName
                    |> Result.bind (fun befores ->
                        numbers towardName
                        |> Result.map (fun afters ->
                            List.zip3 rows befores afters
                            |> List.choose (fun (row, before, after) ->
                                match before, after with
                                | Some b, Some a ->
                                    let change =
                                        if not relative then Some(a - b)
                                        elif b = 0.0 then None
                                        else Some((a - b) / b)

                                    let measured: Row = Map.ofList [ fromName, b :> obj; towardName, a :> obj ]

                                    let keyed =
                                        match Map.tryFind chart.XField row with
                                        | Some x -> Map.add chart.XField x measured
                                        | None -> measured

                                    Some(
                                        match change with
                                        | Some c -> Map.add key (c :> obj) keyed
                                        | None -> keyed
                                    )
                                | _ -> None)
                            :> obj))))
        | ProjectionKind.Pipeline _ -> Error "pipeline projections run through PageProjection.evaluatePipeline"
        | ProjectionKind.Notes _
        | ProjectionKind.Complete _ -> Error "answer-account projections run through PageProjection.evaluateAccount"

    /// Evaluate a chartless answer-account projection (`notes` or `complete`,
    /// WIRE_FORMAT §32.10, D113) directly from `source`'s [[SourceAccount]].
    let evaluateAccount (account: SourceAccount) (kind: ProjectionKind) : Result<obj, string> =
        match kind with
        | ProjectionKind.Notes NotesOutput.Table ->
            let rows: Row list =
                account.Notes
                |> List.map (fun n -> Map.ofList [ "note", Unchecked.nonNull (box n) ])

            Ok(Unchecked.nonNull (box rows))
        | ProjectionKind.Notes NotesOutput.Text ->
            if List.isEmpty account.Notes then
                Ok(Unchecked.nonNull (box Cell.Null))
            else
                Ok(Unchecked.nonNull (box (String.concat "\n" account.Notes)))
        | ProjectionKind.Notes NotesOutput.Boolean -> Ok(Unchecked.nonNull (box (not (List.isEmpty account.Notes))))
        | ProjectionKind.Complete negate ->
            Ok(Unchecked.nonNull (box (if negate then not account.Complete else account.Complete)))
        | _ -> Error "not an answer-account projection"

[<RequireQualifiedAccess>]
module PageDocument =

    /// The document's own kind and version, carried in the document.
    [<Literal>]
    let Kind = "pageDocument"

    [<Literal>]
    let Version = 1

    // ─── the binding rule ────────────────────────────────────────────────────

    /// Every `Binding.Query` read in the tree, as (reader node id, query name),
    /// in tree order — the binding walk's query reads, the one enumeration the
    /// tier keeps of them (`BindingWalk.collect`).
    let queryReads (tree: Node<'Msg>) : (string * string) list =
        (BindingWalk.collect tree).Uses
        |> List.choose (fun u ->
            match u.Use with
            | BindingWalk.BindingUse.Query(name, _) -> Some(u.Reader, name)
            | _ -> None)
        |> List.distinct

    /// Every disagreement between the tree's sources and the sidecar: each
    /// query naming no request, in tree order, then each request neither a
    /// query in the tree nor the `source` of a projection named by a query in
    /// the tree names, in key order. Empty for a bound document.
    let defects (doc: PageDocument) : PageDocumentDefect list =
        let reads = queryReads doc.Tree
        let treeNamed = reads |> List.map snd |> Set.ofList

        let projectionSources =
            doc.Requests
            |> Map.fold
                (fun acc key r ->
                    if Set.contains key treeNamed then
                        match PageRequest.projection r with
                        | Ok(Some p) -> Set.add p.Source acc
                        | _ -> acc
                    else
                        acc)
                Set.empty

        let named = Set.union treeNamed projectionSources

        let dangling =
            reads
            |> List.filter (fun (_, key) -> not (Map.containsKey key doc.Requests))
            |> List.map PageDocumentDefect.DanglingRequestKey

        let unnamed =
            doc.Requests
            |> Map.toList
            |> List.map fst
            |> List.filter (fun key -> not (Set.contains key named))
            |> List.map PageDocumentDefect.UnnamedRequest

        dangling @ unnamed

    /// The page parameters each request depends on, inverted: parameter name to
    /// the request keys a change of it re-resolves. The map a host hands the
    /// bounded driver so a selector re-resolves exactly its dependents.
    let parameterDependents (doc: PageDocument) : Map<string, Set<string>> =
        doc.Requests
        |> Map.fold
            (fun acc key request ->
                request.DependsOn
                |> List.fold
                    (fun acc parameter ->
                        let keys = Map.tryFind parameter acc |> Option.defaultValue Set.empty
                        Map.add parameter (Set.add key keys) acc)
                    acc)
            Map.empty

    // ─── projections (Phase 3014, §32.10) ────────────────────────────────────

    /// The page's projections, by key, in key order: every request of kind
    /// `projection` whose payload reads as one.
    let projections (doc: PageDocument) : (string * PageProjection) list =
        doc.Requests
        |> Map.toList
        |> List.choose (fun (key, r) ->
            match PageRequest.projection r with
            | Ok(Some p) -> Some(key, p)
            | _ -> None)

    /// The rules a stored page is signed under, beyond the binding rule: the two
    /// page rules (`PreEmitValidate.pageRuleDefects`, FUARAN166 / FUARAN167) over
    /// every key of the sidecar, then the projection rules
    /// (`PreEmitValidate.projectionDefects`, FUARAN181–183), each projection held
    /// to the chart it names and to a request that is not itself a projection.
    let ruleDefects (doc: PageDocument) : PreEmitValidate.PreEmitDefect list =
        let keys = doc.Requests |> Map.toList |> List.map fst |> Set.ofList

        let sources =
            doc.Requests
            |> Map.filter (fun _ r -> r.Kind <> PageRequestKind.Projection)
            |> Map.toList
            |> List.map fst
            |> Set.ofList

        PreEmitValidate.pageRuleDefects keys doc.Tree
        @ PreEmitValidate.projectionDefects sources (projections doc) doc.Tree

    /// Compute every projection whose source `results` holds (Phase 3014,
    /// Phase 3368): each one's value, or its refusal naming why, as the
    /// outcomes a host folds into its sources (`BindingSources.applyOutcomes`)
    /// beside its requests' own. A projection whose source `results` does not
    /// hold is not computed.
    ///
    /// `rowsOf` is the reading of a result the host stored (`BindingResolver.resultRows`,
    /// Phase 3236), and `evaluate` is the pipeline evaluator handed in for
    /// `pipeline` projections (`BindingResolver.pagePipelineEvaluator` /
    /// `BindingResolver.pagePipelineEvaluatorFor`, Phase 3368) so `Fuaran.UI`
    /// core holds no direct evaluator reference (Phase 2539). A source the host
    /// refused (`SourceRefusal`) refuses its projections, naming the source.
    let project
        (rowsOf: obj -> Result<Row list * string list, string>)
        (evaluate: Derivation.PipelineEvaluator)
        (doc: PageDocument)
        (sources: BindingSources)
        : SourceOutcome list =
        let charts = PreEmitValidate.chartsById doc.Tree
        let results = sources.QueryResults

        projections doc
        |> List.choose (fun (key, p) ->
            let refuse reason = Error { Source = key; Reason = reason }

            match Map.tryFind p.Source results with
            | None -> None
            | Some(:? SourceRefusal as refused) ->
                Some(refuse (sprintf "its source '%s' was refused: %s" p.Source refused.Reason))
            | Some raw ->
                let account = BindingSources.accountOf p.Source sources

                Some(
                    match p.Kind with
                    | ProjectionKind.Pipeline(steps, output) ->
                        match rowsOf raw with
                        | Error reason -> refuse (sprintf "its source '%s' does not read as rows: %s" p.Source reason)
                        | Ok(rows, columns) ->
                            match PageProjection.evaluatePipeline evaluate key columns rows steps output with
                            | Ok _ when output = ProjectionOutput.Number && not account.Complete ->
                                Ok(key, Unchecked.nonNull (box Cell.Null), SourceAccount.complete)
                            | Ok value -> Ok(key, value, SourceAccount.complete)
                            | Error reason -> refuse reason
                    | ProjectionKind.Notes _
                    | ProjectionKind.Complete _ ->
                        match PageProjection.evaluateAccount account p.Kind with
                        | Ok value -> Ok(key, value, SourceAccount.complete)
                        | Error reason -> refuse reason
                    | ProjectionKind.Sum _
                    | ProjectionKind.Distinct _
                    | ProjectionKind.Difference _ ->
                        let nodeId = defaultArg p.Node ""

                        match Map.tryFind nodeId charts, rowsOf raw with
                        | None, _ -> refuse (sprintf "no chart '%s' draws its source '%s'" nodeId p.Source)
                        | _, Error reason ->
                            refuse (sprintf "its source '%s' does not read as rows: %s" p.Source reason)
                        | Some chart, Ok(rows, columns) ->
                            match PageProjection.evaluate key chart columns rows p with
                            | Ok _ when
                                (match p.Kind with
                                 | ProjectionKind.Sum _ -> not account.Complete
                                 | _ -> false)
                                ->
                                Ok(key, Unchecked.nonNull (box Cell.Null), SourceAccount.complete)
                            | Ok value -> Ok(key, value, SourceAccount.complete)
                            | Error reason -> refuse reason
                ))

    /// Re-resolve a page after `changes` (Phase 2523, Phase 3014, Phase 3368, D113):
    /// the host's resolver is asked again for exactly the requests that depend
    /// on them (`BindingSources.reResolve`), and every projection over a
    /// request that was asked is computed again from its fresh answer (`project`).
    /// The requests' outcomes come first, then the projections', in key order;
    /// a projection is never asked of the host.
    let reResolve
        (rowsOf: obj -> Result<Row list * string list, string>)
        (evaluate: Derivation.PipelineEvaluator)
        (resolve: SourceResolver)
        (check: string -> Fuaran.Core.Schema -> string list)
        (doc: PageDocument)
        (sources: BindingSources)
        (changes: ParameterChange list)
        : SourceOutcome list =
        let asked = BindingSources.reResolve resolve check sources changes
        let fresh = BindingSources.applyOutcomes BindingSources.empty asked
        asked @ project rowsOf evaluate doc fresh

    /// Async twin of [[reResolve]] (D113): asks the host's [[SourceResolverAsync]]
    /// for the requests depending on `changes`, then recomputes every projection
    /// over those freshly answered requests.
    let reResolveAsync
        (rowsOf: obj -> Result<Row list * string list, string>)
        (evaluate: Derivation.PipelineEvaluator)
        (resolve: SourceResolverAsync)
        (check: string -> Fuaran.Core.Schema -> string list)
        (doc: PageDocument)
        (sources: BindingSources)
        (changes: ParameterChange list)
        : Async<SourceOutcome list> =
        async {
            let! asked = BindingSources.reResolveAsync resolve check sources changes
            let fresh = BindingSources.applyOutcomes BindingSources.empty asked
            return asked @ project rowsOf evaluate doc fresh
        }

    // ─── the wire form ───────────────────────────────────────────────────────

    /// One request as its wire form writes it (`requests.<key>`, §32.1).
    let requestJson (request: PageRequest) : JVal =
        JObj(
            [ "kind", JStr request.Kind; "payload", request.Payload ]
            @ (match List.distinct request.DependsOn |> List.sort with
               | [] -> []
               | names -> [ "dependsOn", JArr(names |> List.map JStr) ])
        )

    let private requestsJson (requests: Map<string, PageRequest>) : JVal =
        JObj(requests |> Map.toList |> List.map (fun (key, r) -> key, requestJson r))

    let private provenanceJson (p: PageProvenance) : JVal =
        JObj(
            [ "author", JStr p.Author; "at", JStr p.At ]
            @ (match p.SeededFrom with
               | Some s -> [ "seededFrom", JStr s ]
               | None -> [])
            @ (if Map.isEmpty p.OpsHeads then
                   []
               else
                   [ "opsHeads", JObj(p.OpsHeads |> Map.toList |> List.map (fun (k, v) -> k, JStr v)) ])
        )

    /// The document as one JSON value.
    let toJson (doc: PageDocument) : JVal =
        JObj
            [ "kind", JStr Kind
              "version", JInt Version
              "tree", Generated.encodeNodeJson doc.Tree
              "requests", requestsJson doc.Requests
              "provenance", provenanceJson doc.Provenance ]

    /// The document's canonical text (`Rendering.CrossHost`): what a store
    /// holds, byte for byte.
    let encode (doc: PageDocument) : string =
        Canonical.write Rendering.CrossHost (toJson doc)

    /// The content address of the document's tree: SHA-256 over the tree's
    /// canonical encoding, in the `sha256:` form the program wire pins.
    let treeHash (doc: PageDocument) : string =
        Fuaran.Program.Bounded.ProgramWire.ContentAddressPrefix
        + Hash.sha256Hex (Generated.encodeNode doc.Tree)

    /// The content address of the document's sidecar: SHA-256 over the
    /// canonical encoding of the `requests` object.
    let requestsHash (doc: PageDocument) : string =
        Fuaran.Program.Bounded.ProgramWire.ContentAddressPrefix
        + Hash.sha256Hex (Canonical.write Rendering.CrossHost (requestsJson doc.Requests))

    // ─── reading it back ─────────────────────────────────────────────────────

    let private isDigits (s: string) (start: int) (count: int) : bool =
        Seq.forall System.Char.IsDigit (s.Substring(start, count))

    let private twoDigits (s: string) (start: int) : int =
        (int s.[start] - int '0') * 10 + (int s.[start + 1] - int '0')

    /// `YYYY-MM-DDTHH:MM:SSZ`, by hand, so every runtime reads the same text the
    /// same way.
    let private instant: Decoder<string> =
        Decoder.str
        |> Decoder.andThen (fun s ->
            let shaped =
                s.Length = 20
                && isDigits s 0 4
                && s.[4] = '-'
                && isDigits s 5 2
                && s.[7] = '-'
                && isDigits s 8 2
                && s.[10] = 'T'
                && isDigits s 11 2
                && s.[13] = ':'
                && isDigits s 14 2
                && s.[16] = ':'
                && isDigits s 17 2
                && s.[19] = 'Z'

            if
                shaped
                && twoDigits s 5 >= 1
                && twoDigits s 5 <= 12
                && twoDigits s 8 >= 1
                && twoDigits s 8 <= 31
                && twoDigits s 11 < 24
                && twoDigits s 14 < 60
                && twoDigits s 17 < 60
            then
                Ok s
            else
                Error(RootDecodeCode.OutOfRange, "a UTC instant YYYY-MM-DDTHH:MM:SSZ", "'" + s + "'"))

    let private stringMap: Decoder<Map<string, string>> =
        Decoder.obj
        |> Decoder.bind (fun members ->
            fun _ ->
                members
                |> List.fold
                    (fun acc (k, v) ->
                        acc
                        |> Result.bind (fun (m: Map<string, string>) ->
                            if Map.containsKey k m then
                                Error(
                                    DecodeError.under
                                        (PathSegment.Key k)
                                        (DecodeError.make
                                            DecodeCode.OutOfRange
                                            "each name once"
                                            ("'" + k + "' twice"))
                                )
                            else
                                PageRequest.nonEmptyString v
                                |> Result.map (fun s -> Map.add k s m)
                                |> Result.mapError (DecodeError.under (PathSegment.Key k))))
                    (Ok Map.empty))

    let private provenance: Decoder<PageProvenance> =
        Decoder.closed [ "author"; "at"; "opsHeads"; "seededFrom" ] (fun el ->
            Decoder.field "author" PageRequest.nonEmptyString el
            |> Result.bind (fun author ->
                Decoder.field "at" instant el
                |> Result.bind (fun at ->
                    Decoder.optField "seededFrom" PageRequest.nonEmptyString el
                    |> Result.bind (fun seededFrom ->
                        Decoder.fieldOr "opsHeads" Map.empty stringMap el
                        |> Result.map (fun heads ->
                            { SeededFrom = seededFrom
                              OpsHeads = heads
                              Author = author
                              At = at })))))

    /// One request read back: exactly `kind`, `payload` and `dependsOn`, and a
    /// declared kind's fields checked (`PageRequest.check`).
    let requestDecoder: Decoder<PageRequest> =
        Decoder.closed [ "dependsOn"; "kind"; "payload" ] (fun el ->
            Decoder.field "kind" PageRequest.nonEmptyString el
            |> Result.bind (fun kind ->
                Decoder.field "payload" Decoder.json el
                |> Result.bind (fun payload ->
                    Decoder.fieldOr "dependsOn" [] (PageRequest.names false) el
                    |> Result.bind (fun dependsOn ->
                        let r =
                            { Kind = kind
                              Payload = payload
                              DependsOn = List.sort dependsOn }

                        PageRequest.check r |> Result.map (fun () -> r)))))

    let private requests: Decoder<Map<string, PageRequest>> =
        Decoder.obj
        |> Decoder.bind (fun members ->
            fun _ ->
                members
                |> List.fold
                    (fun acc (k, v) ->
                        acc
                        |> Result.bind (fun (m: Map<string, PageRequest>) ->
                            let at = DecodeError.under (PathSegment.Key k)

                            if k = "" then
                                Error(at (DecodeError.make DecodeCode.OutOfRange "a non-empty request key" "\"\""))
                            elif Map.containsKey k m then
                                Error(
                                    at (
                                        DecodeError.make
                                            DecodeCode.OutOfRange
                                            "each request key once"
                                            ("'" + k + "' twice")
                                    )
                                )
                            else
                                requestDecoder v |> Result.map (fun r -> Map.add k r m) |> Result.mapError at))
                    (Ok Map.empty))

    let private tree: Decoder<Node<obj>> =
        fun el -> Generated.decodeNode (Canonical.write Rendering.CrossHost el)

    let private document: Decoder<PageDocument> =
        fun el ->
            // `kind` and `version` are answered FIRST: a document of another kind
            // is told that, rather than refused for a member it never had to have.
            Decoder.field "kind" Decoder.str el
            |> Result.bind (fun kind ->
                if kind <> Kind then
                    Error(
                        DecodeError.under
                            (PathSegment.Key "kind")
                            (DecodeError.make DecodeCode.UnknownTag ("'" + Kind + "'") ("'" + kind + "'"))
                    )
                else
                    Decoder.field "version" Decoder.int el)
            |> Result.bind (fun version ->
                if version <> Version then
                    Error(
                        DecodeError.under
                            (PathSegment.Key "version")
                            (DecodeError.make DecodeCode.OutOfRange (string Version) (string version))
                    )
                else
                    Decoder.members [ "kind"; "provenance"; "requests"; "tree"; "version" ] el)
            |> Result.bind (fun () ->
                Decoder.field "tree" tree el
                |> Result.bind (fun t ->
                    Decoder.field "requests" requests el
                    |> Result.bind (fun rs ->
                        Decoder.field "provenance" provenance el
                        |> Result.map (fun p ->
                            { Tree = t
                              Requests = rs
                              Provenance = p }))))

    /// Every reason `doc` is not a document `decode` would accept: a request
    /// of a declared kind whose fields are ill-formed (the first, `Malformed`,
    /// its path from the document root), then the binding rule (`Unbound`).
    /// `Ok ()` for a document built in code that decodes as itself.
    let validate (doc: PageDocument) : Result<unit, PageRefusal> =
        let payloadFault =
            doc.Requests
            |> Map.toList
            |> List.tryPick (fun (key, r) ->
                match PageRequest.check r with
                | Ok() -> None
                | Error e -> Some(DecodeError.within [ PathSegment.Key "requests"; PathSegment.Key key ] e))

        match payloadFault with
        | Some e -> Error(PageRefusal.Malformed e)
        | None ->
            match defects doc with
            | [] -> Ok()
            | ds -> Error(PageRefusal.Unbound ds)

    /// Read a page document: one version, every undeclared member refused, each
    /// declared request kind's fields checked, and then the binding rule — a
    /// query naming no request, or a request no query names, refuses the
    /// document with every such defect named.
    let decode (json: string) : Result<PageDocument, PageRefusal> =
        Decoder.parse ReadOptions.strict json
        |> Result.bind document
        |> Result.mapError PageRefusal.Malformed
        |> Result.bind (fun doc ->
            match defects doc with
            | [] -> Ok doc
            | ds -> Error(PageRefusal.Unbound ds))
