module Fuaran.UI.Recipe

// ============================================================================
//  Phase 2778 (D103) — the recipe export: a published figure can be recomputed
//  by its reader.
//
//  Phase 2768 exports the rows a `Chart` or `DataGrid` shows; Phase 2749 traces
//  a pipeline binding step by step in process. For a computed figure, the CSV
//  carries the answer and not the working. A recipe packages the working into
//  one canonical cross-host JSON document (`FuaranRecipeV1`):
//
//   - `source`      resolved primary input `Table` (omitted under the disclosure
//                   rule for host-resolved sources unless permitted by the host)
//   - `sources`     resolved secondary `DataSource.Ref` tables read by `join` or
//                   set/prediction steps (omitted when empty or undisclosed)
//   - `pipeline`    written pipeline steps in canonical wire form
//   - `parameters`  bound scalar `env`, bound `lists`, and pruned `unbound` names
//   - `result`      resulting `Table` (with D99 withheld-row cells cleared on a
//                   chart declaring `withheldField`)
//   - `stamp`       `specHash`, `sourceFingerprint` (when `source` is disclosed),
//                   `pipelineHash`, `evaluatorVersion`, and `loweringVersion`
//
//  Depends on `FSharp.Core`, `Fuaran.Core` and `Fuaran.Compute` alone; compiles
//  identically on .NET and Fable.
// ============================================================================

open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI.Types

/// The `$type` tag of a canonical recipe document (D103).
[<Literal>]
let documentType = "FuaranRecipeV1"

/// Cross-host semantic version of the pipeline reference evaluation contract.
[<Literal>]
let evaluatorVersion = "pipeline-eval@1"

/// Cross-host semantic version of the chart lowering (`Charts.loweringVersion`).
[<Literal>]
let chartLoweringVersion = "chart-lowering@1"

/// Cross-host semantic version of the bound data-grid projection.
[<Literal>]
let gridLoweringVersion = "grid-lowering@1"

/// Cross-host semantic version of a standalone binding recipe outside a figure.
[<Literal>]
let bindingLoweringVersion = "binding@1"

let private recognisedLoweringVersions =
    [ chartLoweringVersion; gridLoweringVersion; bindingLoweringVersion ]

/// Where a pipeline's input rows came from (D103).
[<RequireQualifiedAccess>]
type SourceOrigin =
    /// Embedded in `TransformSource.Data(Embedded _)`, `Derivation.exprFrame`,
    /// `TransformSource.Live(Binding.Static _, _)`, or an inline default snapshot
    /// of a `State`, `Filter` or `Selection` source with no host store override.
    | InlineOrEmbedded
    /// Resolved by the host at render or query time (`Ref`, `Query`, a populated
    /// `State` / `Filter` / `Selection` entry, or an un-named host closure).
    | HostResolved of name: string option

/// Whether a recipe over a host-resolved source may disclose its raw input rows (D103).
/// Inline and embedded sources are already in the document and always disclose their
/// rows when export is offered (except when D99 withholds chart cells).
[<RequireQualifiedAccess>]
type SourceDisclosure =
    /// The default: host-resolved sources disclose result rows, pipeline, parameters
    /// and stamp only; raw host-resolved source rows are omitted.
    | ResultOnly
    /// Only the named host-resolved sources may disclose their raw source rows; any
    /// other host-resolved source makes the recipe result-only.
    | AllowSources of names: Set<string>
    /// Every resolved source may disclose its raw source rows.
    | AllowAll

/// Helpers over `SourceDisclosure`.
[<RequireQualifiedAccess>]
module SourceDisclosure =

    /// Whether `disclosure` permits disclosing raw input rows from `origin`.
    let permits (disclosure: SourceDisclosure) (origin: SourceOrigin) : bool =
        match origin with
        | SourceOrigin.InlineOrEmbedded -> true
        | SourceOrigin.HostResolved(Some name) ->
            match disclosure with
            | SourceDisclosure.ResultOnly -> false
            | SourceDisclosure.AllowSources allowed -> Set.contains name allowed
            | SourceDisclosure.AllowAll -> true
        | SourceOrigin.HostResolved None ->
            match disclosure with
            | SourceDisclosure.AllowAll -> true
            | SourceDisclosure.ResultOnly
            | SourceDisclosure.AllowSources _ -> false

/// Active parameter bindings in force when a recipe's pipeline was evaluated.
type RecipeParameters =
    {
        /// Bound scalar parameters (`$param` in expressions and slots).
        Env: Map<string, Cell>
        /// Bound list parameters (`inParam` / `interpolate` knot lists).
        Lists: Map<string, Cell list>
        /// Unbound parameter names whose `filter` steps `Derivation.effectivePipeline` pruned.
        Unbound: Set<string>
    }

/// Builders over `RecipeParameters`.
[<RequireQualifiedAccess>]
module RecipeParameters =

    /// No bound or unbound parameters.
    let empty: RecipeParameters =
        { Env = Map.empty
          Lists = Map.empty
          Unbound = Set.empty }

/// Provenance stamp of a recipe (D103).
type RecipeStamp =
    {
        /// `sha256:<hex>` over the canonical CrossHost wire JSON of the figure's
        /// `NodeKind` (or standalone `Binding`).
        SpecHash: string
        /// `sha256:<hex>` over the disclosed source table(s), or `None` when source
        /// rows are omitted under the disclosure rule.
        SourceFingerprint: string option
        /// `sha256:<hex>` over the canonical CrossHost JSON of `(pipeline, parameters)`.
        PipelineHash: string
        /// Cross-host evaluator version identity (`pipeline-eval@1`).
        EvaluatorVersion: string
        /// Cross-host lowering version identity (`chart-lowering@1`, `grid-lowering@1`, or `binding@1`).
        LoweringVersion: string
    }

/// A portable, self-verifying record of how a computed figure was produced (D103).
type Recipe =
    {
        /// Resolved primary input table, or `None` when omitted under the disclosure rule.
        Source: Table option
        /// Resolved secondary `DataSource.Ref` tables read by pipeline steps, when disclosed.
        Sources: Map<string, Table>
        /// Written pipeline steps in canonical order.
        Pipeline: Transform list
        /// Parameter values in force during evaluation.
        Parameters: RecipeParameters
        /// Resulting table after evaluating the effective pipeline.
        Result: Table
        /// Provenance stamp binding specification, source, pipeline and versions.
        Stamp: RecipeStamp
    }

/// Resolved inputs required to build a recipe from a binding.
type RecipeSources =
    {
        /// Primary input table (overridden automatically when the binding carries an
        /// `Embedded` table, a primary `DataSource.Ref` resolved via `Resolve`, or `Binding.Expr`).
        Input: Table
        /// Provenance origin of `Input`.
        Origin: SourceOrigin
        /// Bound scalar parameters.
        Env: Map<string, Cell>
        /// Bound list parameters.
        Lists: Map<string, Cell list>
        /// Unbound parameter names.
        Unbound: Set<string>
        /// Resolver for named `DataSource.Ref` tables.
        Resolve: string -> Result<Table, EvalError>
    }

/// Builders over `RecipeSources`.
[<RequireQualifiedAccess>]
module RecipeSources =

    /// An inline or embedded table with no parameters and no `Ref` resolver.
    let ofTable (input: Table) : RecipeSources =
        { Input = input
          Origin = SourceOrigin.InlineOrEmbedded
          Env = Map.empty
          Lists = Map.empty
          Unbound = Set.empty
          Resolve = Derivation.noResolve }

    /// A host-resolved table registered under `name`, with `Resolve` answering `input` for `name`.
    let ofHostTable (name: string) (input: Table) : RecipeSources =
        { Input = input
          Origin = SourceOrigin.HostResolved(Some name)
          Env = Map.empty
          Lists = Map.empty
          Unbound = Set.empty
          Resolve =
            fun requested ->
                if requested = name then
                    Ok input
                else
                    Derivation.noResolve requested }

    /// Lift `Derivation.DerivationSources` paired with its `SourceOrigin`.
    let ofDerivation (origin: SourceOrigin) (sources: Derivation.DerivationSources) : RecipeSources =
        { Input = sources.Input
          Origin = origin
          Env = sources.Env
          Lists = sources.Lists
          Unbound = sources.Unbound
          Resolve = sources.Resolve }

/// Which figure or standalone binding a recipe stamps.
[<RequireQualifiedAccess>]
type RecipeSubject<'Msg> =
    /// A `Chart` figure (`loweringVersion = "chart-lowering@1"`, D99 withheld-row rule applied).
    | Chart of ChartSpec<'Msg>
    /// A bound `DataGrid` figure (`loweringVersion = "grid-lowering@1"`).
    | DataGrid of DataGridSpec<'Msg>
    /// A standalone pipeline binding outside a figure (`loweringVersion = "binding@1"`).
    | Standalone

/// Why a recipe could not be built for a binding.
[<RequireQualifiedAccess>]
type RecipeBuildRefusal =
    /// The binding carries no pipeline (`Static`, `Query`, `State`, etc.).
    | NoPipeline of Derivation.DerivationRefusal
    /// Input or secondary `Ref` resolution failed.
    | Unresolved of reason: string
    /// Pipeline evaluation failed in the reference evaluator.
    | EvaluationFailed of reason: string
    /// D99 clause 4: a `Chart` declares `withheldField` over an inline or embedded
    /// pipeline table, so its `specHash` would vary with withheld values.
    | WithheldSourceInSpec

/// Readers over `RecipeBuildRefusal`.
[<RequireQualifiedAccess>]
module RecipeBuildRefusal =

    /// Human-readable description of why no recipe was produced.
    let describe (refusal: RecipeBuildRefusal) : string =
        match refusal with
        | RecipeBuildRefusal.NoPipeline r -> Derivation.DerivationRefusal.describe r
        | RecipeBuildRefusal.Unresolved reason -> "recipe source unresolved: " + reason
        | RecipeBuildRefusal.EvaluationFailed reason -> "recipe evaluation failed: " + reason
        | RecipeBuildRefusal.WithheldSourceInSpec ->
            "recipe omitted: a chart declaring withheldField over an inline or embedded pipeline table carries no self-describing stamp (D99)"

/// Typed failure returned when verifying a recipe (D103).
[<RequireQualifiedAccess>]
type RecipeFailure =
    /// The text or JSON is not a well-formed `FuaranRecipeV1` document.
    | InvalidFormat of reason: string
    /// The recipe is result-only (or omits a required `Ref` source) under the
    /// host-resolved source disclosure rule, so it cannot be re-evaluated without the source.
    | UndisclosedSource of reason: string
    /// `source` (or `sources`) does not match `stamp.sourceFingerprint`.
    | Source of reason: string
    /// `(pipeline, parameters)` does not match `stamp.pipelineHash`, or pipeline
    /// evaluation failed in the reference evaluator.
    | Pipeline of reason: string
    /// Re-evaluating the pipeline over `source` produced a table different from `result`.
    | Result of reason: string
    /// `stamp` carries an unrecognised version, malformed digest, incoherent
    /// source-fingerprint presence, or a `specHash` different from the expected figure.
    | Stamp of reason: string

/// Readers over `RecipeFailure`.
[<RequireQualifiedAccess>]
module RecipeFailure =

    /// Stable machine/CLI category token naming what failed (`source`, `pipeline`, `result`, `stamp`,
    /// `undisclosed-source`, or `invalid-format`).
    let kind (failure: RecipeFailure) : string =
        match failure with
        | RecipeFailure.Source _ -> "source"
        | RecipeFailure.Pipeline _ -> "pipeline"
        | RecipeFailure.Result _ -> "result"
        | RecipeFailure.Stamp _ -> "stamp"
        | RecipeFailure.UndisclosedSource _ -> "undisclosed-source"
        | RecipeFailure.InvalidFormat _ -> "invalid-format"

    /// Human-readable diagnostic naming the failing component and detail.
    let describe (failure: RecipeFailure) : string =
        match failure with
        | RecipeFailure.Source reason -> "source mismatch: " + reason
        | RecipeFailure.Pipeline reason -> "pipeline mismatch: " + reason
        | RecipeFailure.Result reason -> "result mismatch: " + reason
        | RecipeFailure.Stamp reason -> "stamp mismatch: " + reason
        | RecipeFailure.UndisclosedSource reason -> "undisclosed source: " + reason
        | RecipeFailure.InvalidFormat reason -> "invalid recipe: " + reason

// ─── Provenance & canonical encoding helpers ─────────────────────────────────

let private canonical (v: JVal) : string = Canonical.write Rendering.CrossHost v

let private sha256Prefixed (preimage: string) : string = "sha256:" + Hash.sha256Hex preimage

let private isLowerHex (c: char) : bool =
    (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')

/// Whether `s` is a canonical `sha256:<64 lowercase hex>` digest.
let isSha256Digest (s: string) : bool =
    s.Length = 71
    && s.Substring(0, 7) = "sha256:"
    && (let mutable ok = true

        for i in 7..70 do
            if not (isLowerHex s[i]) then
                ok <- false

        ok)

/// Canonical CrossHost wire JSON of a `NodeKind`.
let nodeKindWireJson<'Msg> (kind: NodeKind<'Msg>) : string =
    canonical (Generated.encodeNodeKindJson kind)

/// `sha256:<hex>` over `nodeKindWireJson kind`.
let nodeKindSpecHash<'Msg> (kind: NodeKind<'Msg>) : string = sha256Prefixed (nodeKindWireJson kind)

let private bindingSpecHash<'T> (binding: Binding<'T>) : string =
    let encoded =
        Generated.encodeBindingJson (fun _ -> JStr RowCodec.opaqueSentinel) binding

    sha256Prefixed (canonical encoded)

/// Whether `binding` carries an executable pipeline (`Binding.Transform` or `Binding.Expr`).
let hasPipeline<'T> (binding: Binding<'T>) : bool =
    match binding with
    | Binding.Transform _
    | Binding.Expr _ -> true
    | _ -> false

/// Classify the provenance origin of a `TransformSource` against a render's `BindingSources`.
let originOfTransformSource (sources: BindingSources) (source: TransformSource) : SourceOrigin =
    match source with
    | TransformSource.Data(DataSource.Embedded _) -> SourceOrigin.InlineOrEmbedded
    | TransformSource.Data(DataSource.Ref name) -> SourceOrigin.HostResolved(Some name)
    | TransformSource.Live(liveBinding, _) ->
        match liveBinding with
        | Binding.Static _ -> SourceOrigin.InlineOrEmbedded
        | Binding.Query(name, _, _) -> SourceOrigin.HostResolved(Some name)
        | Binding.State(key, defaultValue) ->
            if Map.containsKey key sources.State || Option.isNone defaultValue then
                SourceOrigin.HostResolved(Some key)
            else
                SourceOrigin.InlineOrEmbedded
        | Binding.Filter(name, defaultValue) ->
            if Map.containsKey name sources.Filters || Option.isNone defaultValue then
                SourceOrigin.HostResolved(Some name)
            else
                SourceOrigin.InlineOrEmbedded
        | Binding.Selection(nodeId, _, defaultValue, _) ->
            if Map.containsKey (NodeId nodeId) sources.Selections || Option.isNone defaultValue then
                SourceOrigin.HostResolved(Some nodeId)
            else
                SourceOrigin.InlineOrEmbedded
        | _ -> SourceOrigin.HostResolved None

let rec private statesTable (binding: Binding<JVal>) : bool =
    match binding with
    | Binding.Static value
    | Binding.Filter(_, value)
    | Binding.State(_, value)
    | Binding.Selection(_, _, value, _) -> value.IsSome
    | Binding.Local(_, _, initialFrom, _, _, _, _) -> statesTable initialFrom
    | _ -> false

let private isEmbeddedSource (ds: DataSource) : bool =
    match ds with
    | DataSource.Embedded _ -> true
    | DataSource.Ref _ -> false

/// D99 clause 4 check for a pipeline-bound `ChartSpec`: when `WithheldField` is set,
/// an inline or embedded table in `spec.Source` (or in any pipeline step) cannot
/// stamp a `specHash` free of withheld input cells.
let private chartSpecAllowsStamp<'Msg> (spec: ChartSpec<'Msg>) : bool =
    match spec.WithheldField with
    | None -> true
    | Some _ ->
        match spec.Source with
        | Binding.Transform(from, pipeline, _) ->
            let inlineFrom =
                match from with
                | TransformSource.Data ds -> isEmbeddedSource ds
                | TransformSource.Live(b, _) -> statesTable b

            let inlineStep =
                pipeline |> List.exists (Transform.sourcesOf >> List.exists isEmbeddedSource)

            not (inlineFrom || inlineStep)
        | _ -> true

/// Whether a `ChartSpec` carries a `Binding.Transform` pipeline whose recipe may be
/// offered when reader export is allowed (excluding D99 clause-4 inline-withheld charts).
let canOfferForChart<'Msg> (spec: ChartSpec<'Msg>) : bool =
    match spec.Source with
    | Binding.Transform _ -> chartSpecAllowsStamp spec
    | _ -> false

/// Whether a `DataGridSpec` carries a `Binding.Transform` pipeline whose recipe may be
/// offered when reader export is allowed.
let canOfferForGrid<'Msg> (spec: DataGridSpec<'Msg>) : bool =
    Option.isNone spec.StaticRows
    && (match spec.Source with
        | Binding.Transform _ -> true
        | _ -> false)

/// D99 result-table redaction for a `ChartSpec`: clears every cell outside
/// `withheldField :: ChartMarks.positionsOf spec` on rows where `withheldField` is `true`.
/// Returns `(redactedTable, anyRowWithheld)`.
let private redactWithheldTable<'Msg> (spec: ChartSpec<'Msg>) (table: Table) : Table * bool =
    match spec.WithheldField with
    | None -> table, false
    | Some flag ->
        match Table.tryColumn flag table with
        | None -> table, false
        | Some flagCol ->
            let rowCount = Table.rowCount table
            let isWithheld i = Column.cell i flagCol = Cell.Bool true
            let anyWithheld = [ 0 .. rowCount - 1 ] |> List.exists isWithheld

            if not anyWithheld then
                table, false
            else
                let kept = set (flag :: ChartMarks.positionsOf spec)

                let columns =
                    List.zip table.Schema table.Columns
                    |> List.map (fun (field, col) ->
                        if kept.Contains field.Name then
                            col
                        else
                            let cells =
                                [ for i in 0 .. rowCount - 1 -> if isWithheld i then Cell.Null else Column.cell i col ]

                            match Column.ofCells field.Name field.Type cells with
                            | Ok redacted -> redacted
                            | Error _ -> col)

                { table with Columns = columns }, true

let private cellJson (cell: Cell) : JVal = DataFrameCodec.encodeExpr (Lit cell)

let private cellOfJson (path: string) (v: JVal) : Result<Cell, string> =
    match DataFrameCodec.decodeExpr v with
    | Ok(Lit cell) -> Ok cell
    | Ok _ -> Error(path + ": expected a literal cell expression")
    | Error e -> Error(sprintf "%s: %A" path e)

let private parametersJson (p: RecipeParameters) : JVal =
    let unboundSorted =
        p.Unbound
        |> Set.toList
        |> List.sortWith (fun a b -> System.String.CompareOrdinal(a, b))

    JObj(
        (if Map.isEmpty p.Env then
             []
         else
             [ "env", JObj [ for KeyValue(k, c) in p.Env -> k, cellJson c ] ])
        @ (if Map.isEmpty p.Lists then
               []
           else
               [ "lists", JObj [ for KeyValue(k, cs) in p.Lists -> k, JArr(List.map cellJson cs) ] ])
        @ (if List.isEmpty unboundSorted then
               []
           else
               [ "unbound", JArr(List.map JStr unboundSorted) ])
    )

let private pipelineJson (pipeline: Transform list) : JVal =
    JArr(List.map DataFrameCodec.encodeTransform pipeline)

/// Compute the canonical `pipelineHash` over `(pipeline, parameters)` (D103).
let pipelineHashOf (pipeline: Transform list) (parameters: RecipeParameters) : string =
    let payload =
        JObj [ "parameters", parametersJson parameters; "pipeline", pipelineJson pipeline ]

    sha256Prefixed ("fuaran-recipe-pipeline:v1\n" + canonical payload)

let private sourcePayloadJson (source: Table) (sources: Map<string, Table>) : JVal =
    let primary = ColumnCodec.encodeJson (DataSource.Embedded source)

    if Map.isEmpty sources then
        primary
    else
        JObj
            [ "primary", primary
              "refs", JObj [ for KeyValue(k, t) in sources -> k, ColumnCodec.encodeJson (DataSource.Embedded t) ] ]

/// Compute the canonical `sourceFingerprint` over `source` and any secondary `sources` (D103).
let sourceFingerprintOf (source: Table) (sources: Map<string, Table>) : string =
    sha256Prefixed ("fuaran-recipe-source:v1\n" + canonical (sourcePayloadJson source sources))

let private referencedNames (steps: Transform list) : string list =
    steps
    |> List.collect Transform.sourcesOf
    |> List.choose (fun ds ->
        match ds with
        | DataSource.Ref name -> Some name
        | DataSource.Embedded _ -> None)
    |> List.distinct
    |> List.sortWith (fun a b -> System.String.CompareOrdinal(a, b))

// ─── Building a recipe ───────────────────────────────────────────────────────

/// Build a recipe for `subject` and `binding` over `sources` under `disclosure`,
/// running the pipeline through the caller-supplied `evaluate` function (D103, Phase 2539).
///
/// Hosts using the pinned reference evaluator call `Fuaran.UI.RecipeEval.buildFor`
/// (from the opt-in `Fuaran.UI.Query` package).
let buildForWith<'T, 'Msg>
    (evaluate: Derivation.PipelineEvaluator)
    (disclosure: SourceDisclosure)
    (subject: RecipeSubject<'Msg>)
    (sources: RecipeSources)
    (binding: Binding<'T>)
    : Result<Recipe, RecipeBuildRefusal> =
    match Derivation.pipelineOf binding with
    | Error refusal -> Error(RecipeBuildRefusal.NoPipeline refusal)
    | Ok(derivationSubject, writtenPipeline) ->
        let stampInfo =
            match subject with
            | RecipeSubject.Chart spec ->
                if not (chartSpecAllowsStamp spec) then
                    Error RecipeBuildRefusal.WithheldSourceInSpec
                else
                    Ok(nodeKindSpecHash (NodeKind.Chart spec), chartLoweringVersion)
            | RecipeSubject.DataGrid spec -> Ok(nodeKindSpecHash (NodeKind.DataGrid spec), gridLoweringVersion)
            | RecipeSubject.Standalone -> Ok(bindingSpecHash binding, bindingLoweringVersion)

        match stampInfo with
        | Error refusal -> Error refusal
        | Ok(specHash, loweringVer) ->
            let inputAndOrigin =
                match derivationSubject, binding with
                | Derivation.DerivationSubject.Expr, _ -> Ok(Derivation.exprFrame, SourceOrigin.InlineOrEmbedded)
                | _, Binding.Transform(TransformSource.Data(DataSource.Embedded embeddedTable), _, _) ->
                    Ok(embeddedTable, SourceOrigin.InlineOrEmbedded)
                | _, Binding.Transform(TransformSource.Data(DataSource.Ref name), _, _) ->
                    match sources.Origin with
                    | SourceOrigin.HostResolved(Some held) when held = name -> Ok(sources.Input, sources.Origin)
                    | _ ->
                        match sources.Resolve name with
                        | Ok resolvedTable -> Ok(resolvedTable, SourceOrigin.HostResolved(Some name))
                        | Error e -> Error(RecipeBuildRefusal.Unresolved(Derivation.formatEvalError e))
                | _ -> Ok(sources.Input, sources.Origin)

            match inputAndOrigin with
            | Error refusal -> Error refusal
            | Ok(inputTable, primaryOrigin) ->
                let parameters: RecipeParameters =
                    { Env = sources.Env
                      Lists = sources.Lists
                      Unbound = sources.Unbound }

                let effective =
                    Derivation.effectivePipeline parameters.Lists parameters.Unbound writtenPipeline

                let appliedRefs = referencedNames effective
                let allRefs = referencedNames writtenPipeline

                let rec resolveRefs acc names =
                    match names with
                    | [] -> Ok acc
                    | name :: rest ->
                        match sources.Resolve name with
                        | Ok t -> resolveRefs (Map.add name t acc) rest
                        | Error e -> Error(RecipeBuildRefusal.Unresolved(Derivation.formatEvalError e))

                match resolveRefs Map.empty appliedRefs with
                | Error refusal -> Error refusal
                | Ok resolvedAppliedRefs ->
                    let resolver name =
                        match Map.tryFind name resolvedAppliedRefs with
                        | Some t -> Ok t
                        | None -> sources.Resolve name

                    match evaluate resolver parameters.Env effective inputTable with
                    | Error msg -> Error(RecipeBuildRefusal.EvaluationFailed msg)
                    | Ok rawResult ->
                        let finalResult, anyWithheld =
                            match subject with
                            | RecipeSubject.Chart spec -> redactWithheldTable spec rawResult
                            | RecipeSubject.DataGrid _
                            | RecipeSubject.Standalone -> rawResult, false

                        let allSecondaryResolved =
                            allRefs
                            |> List.fold
                                (fun acc name ->
                                    match acc with
                                    | None -> None
                                    | Some m ->
                                        match Map.tryFind name m with
                                        | Some _ -> Some m
                                        | None ->
                                            match sources.Resolve name with
                                            | Ok t -> Some(Map.add name t m)
                                            | Error _ -> None)
                                (Some resolvedAppliedRefs)

                        let canDiscloseSources =
                            not anyWithheld
                            && SourceDisclosure.permits disclosure primaryOrigin
                            && (allRefs
                                |> List.forall (fun n ->
                                    SourceDisclosure.permits disclosure (SourceOrigin.HostResolved(Some n))))
                            && Option.isSome allSecondaryResolved

                        let disclosedSource, disclosedRefs, sourceFp =
                            match canDiscloseSources, allSecondaryResolved with
                            | true, Some refsMap ->
                                Some inputTable, refsMap, Some(sourceFingerprintOf inputTable refsMap)
                            | _ -> None, Map.empty, None

                        let stamp: RecipeStamp =
                            { SpecHash = specHash
                              SourceFingerprint = sourceFp
                              PipelineHash = pipelineHashOf writtenPipeline parameters
                              EvaluatorVersion = evaluatorVersion
                              LoweringVersion = loweringVer }

                        Ok
                            { Source = disclosedSource
                              Sources = disclosedRefs
                              Pipeline = writtenPipeline
                              Parameters = parameters
                              Result = finalResult
                              Stamp = stamp }

/// Build a standalone recipe from `binding` and `sources` under `disclosure`,
/// using the caller-supplied `evaluate` function (Phase 2539).
let buildWith<'T>
    (evaluate: Derivation.PipelineEvaluator)
    (disclosure: SourceDisclosure)
    (sources: RecipeSources)
    (binding: Binding<'T>)
    : Result<Recipe, RecipeBuildRefusal> =
    buildForWith evaluate disclosure RecipeSubject.Standalone sources binding

/// Build a recipe for a `Chart` figure over `sources` under `disclosure`,
/// using the caller-supplied `evaluate` function (Phase 2539).
let forChartWith<'Msg>
    (evaluate: Derivation.PipelineEvaluator)
    (disclosure: SourceDisclosure)
    (sources: RecipeSources)
    (spec: ChartSpec<'Msg>)
    : Result<Recipe, RecipeBuildRefusal> =
    buildForWith evaluate disclosure (RecipeSubject.Chart spec) sources spec.Source

/// Build a recipe for a bound `DataGrid` figure over `sources` under `disclosure`,
/// using the caller-supplied `evaluate` function (Phase 2539).
let forGridWith<'Msg>
    (evaluate: Derivation.PipelineEvaluator)
    (disclosure: SourceDisclosure)
    (sources: RecipeSources)
    (spec: DataGridSpec<'Msg>)
    : Result<Recipe, RecipeBuildRefusal> =
    buildForWith evaluate disclosure (RecipeSubject.DataGrid spec) sources spec.Source

// ─── Canonical JSON codec (`FuaranRecipeV1`, zero nulls) ─────────────────────

let private stampJson (stamp: RecipeStamp) : JVal =
    JObj(
        [ "evaluatorVersion", JStr stamp.EvaluatorVersion
          "loweringVersion", JStr stamp.LoweringVersion
          "pipelineHash", JStr stamp.PipelineHash
          "specHash", JStr stamp.SpecHash ]
        @ (stamp.SourceFingerprint
           |> Option.map (fun fp -> "sourceFingerprint", JStr fp)
           |> Option.toList)
    )

/// Project `recipe` to its `JVal` AST (`$type = "FuaranRecipeV1"`, zero `null`s).
let toJson (recipe: Recipe) : JVal =
    let fields =
        (recipe.Source
         |> Option.map (fun s -> "source", ColumnCodec.encodeJson (DataSource.Embedded s))
         |> Option.toList)
        @ (if Map.isEmpty recipe.Sources then
               []
           else
               [ "sources",
                 JObj [ for KeyValue(k, t) in recipe.Sources -> k, ColumnCodec.encodeJson (DataSource.Embedded t) ] ])
        @ [ "parameters", parametersJson recipe.Parameters
            "pipeline", pipelineJson recipe.Pipeline
            "result", ColumnCodec.encodeJson (DataSource.Embedded recipe.Result)
            "stamp", stampJson recipe.Stamp ]

    Canonical.typed documentType fields

/// Encode `recipe` to canonical CrossHost JSON text (deterministic UTF-8 string).
let encode (recipe: Recipe) : string = canonical (toJson recipe)

module private Read =

    let fields (path: string) (allowed: string list) (v: JVal) : Result<(string * JVal) list, string> =
        match v with
        | JObj fs ->
            let rec check seen rest =
                match rest with
                | [] -> Ok fs
                | (k, _) :: tail ->
                    if not (List.contains k allowed) then
                        Error(sprintf "%s: '%s' is not a member of %s" path k documentType)
                    elif Set.contains k seen then
                        Error(sprintf "%s: duplicate member '%s'" path k)
                    else
                        check (Set.add k seen) tail

            check Set.empty fs
        | _ -> Error(path + ": expected an object")

    let tryMember (name: string) (fs: (string * JVal) list) : JVal option =
        fs |> List.tryPick (fun (k, v) -> if k = name then Some v else None)

    let required (path: string) (name: string) (fs: (string * JVal) list) : Result<JVal, string> =
        match tryMember name fs with
        | Some v -> Ok v
        | None -> Error(sprintf "%s: missing required member '%s'" path name)

    let str (path: string) (v: JVal) : Result<string, string> =
        match v with
        | JStr s -> Ok s
        | _ -> Error(path + ": expected a string")

    let embeddedTable (path: string) (v: JVal) : Result<Table, string> =
        match ColumnCodec.decodeJson v with
        | Ok(DataSource.Embedded t) -> Ok t
        | Ok(DataSource.Ref name) -> Error(sprintf "%s: expected an embedded columnar table, got ref '%s'" path name)
        | Error e -> Error(path + ": " + ColumnCodec.errorString e)

    let items (path: string) (read: string -> JVal -> Result<'a, string>) (v: JVal) : Result<'a list, string> =
        match v with
        | JArr xs ->
            let rec go i acc rest =
                match rest with
                | [] -> Ok(List.rev acc)
                | item :: tail ->
                    match read (sprintf "%s[%d]" path i) item with
                    | Ok x -> go (i + 1) (x :: acc) tail
                    | Error e -> Error e

            go 0 [] xs
        | _ -> Error(path + ": expected an array")

    let objMap (path: string) (read: string -> JVal -> Result<'a, string>) (v: JVal) : Result<Map<string, 'a>, string> =
        match v with
        | JObj entries ->
            let rec go seen acc rest =
                match rest with
                | [] -> Ok acc
                | (k, item) :: tail ->
                    if Set.contains k seen then
                        Error(sprintf "%s: duplicate key '%s'" path k)
                    else
                        match read (path + "." + k) item with
                        | Ok x -> go (Set.add k seen) (Map.add k x acc) tail
                        | Error e -> Error e

            go Set.empty Map.empty entries
        | _ -> Error(path + ": expected an object")

let private parametersOfJson (path: string) (v: JVal) : Result<RecipeParameters, string> =
    Read.fields path [ "env"; "lists"; "unbound" ] v
    |> Result.bind (fun fs ->
        let envR =
            match Read.tryMember "env" fs with
            | None -> Ok Map.empty
            | Some e -> Read.objMap (path + ".env") cellOfJson e

        let listsR =
            match Read.tryMember "lists" fs with
            | None -> Ok Map.empty
            | Some l -> Read.objMap (path + ".lists") (fun p arr -> Read.items p cellOfJson arr) l

        let unboundR =
            match Read.tryMember "unbound" fs with
            | None -> Ok Set.empty
            | Some u -> Read.items (path + ".unbound") Read.str u |> Result.map Set.ofList

        envR
        |> Result.bind (fun env ->
            listsR
            |> Result.bind (fun lists ->
                unboundR
                |> Result.map (fun unbound ->
                    { Env = env
                      Lists = lists
                      Unbound = unbound }))))

let private stampOfJson (path: string) (v: JVal) : Result<RecipeStamp, string> =
    Read.fields
        path
        [ "evaluatorVersion"
          "loweringVersion"
          "pipelineHash"
          "sourceFingerprint"
          "specHash" ]
        v
    |> Result.bind (fun fs ->
        Read.required path "specHash" fs
        |> Result.bind (Read.str (path + ".specHash"))
        |> Result.bind (fun specHash ->
            Read.required path "pipelineHash" fs
            |> Result.bind (Read.str (path + ".pipelineHash"))
            |> Result.bind (fun pipelineHash ->
                Read.required path "evaluatorVersion" fs
                |> Result.bind (Read.str (path + ".evaluatorVersion"))
                |> Result.bind (fun evalVer ->
                    Read.required path "loweringVersion" fs
                    |> Result.bind (Read.str (path + ".loweringVersion"))
                    |> Result.bind (fun lowVer ->
                        let sourceFpR =
                            match Read.tryMember "sourceFingerprint" fs with
                            | None -> Ok None
                            | Some fp -> Read.str (path + ".sourceFingerprint") fp |> Result.map Some

                        sourceFpR
                        |> Result.map (fun sourceFp ->
                            { SpecHash = specHash
                              SourceFingerprint = sourceFp
                              PipelineHash = pipelineHash
                              EvaluatorVersion = evalVer
                              LoweringVersion = lowVer }))))))

/// Decode a `Recipe` from its `JVal` AST.
let ofJson (v: JVal) : Result<Recipe, RecipeFailure> =
    let parsed =
        Read.fields "$" [ "$type"; "parameters"; "pipeline"; "result"; "source"; "sources"; "stamp" ] v
        |> Result.bind (fun fs ->
            Read.required "$" "$type" fs
            |> Result.bind (Read.str "$.$type")
            |> Result.bind (fun tag ->
                if tag <> documentType then
                    Error(sprintf "$.$type: expected '%s', got '%s'" documentType tag)
                else
                    Ok())
            |> Result.bind (fun () ->
                let sourceR =
                    match Read.tryMember "source" fs with
                    | None -> Ok None
                    | Some s -> Read.embeddedTable "$.source" s |> Result.map Some

                let sourcesR =
                    match Read.tryMember "sources" fs with
                    | None -> Ok Map.empty
                    | Some s -> Read.objMap "$.sources" Read.embeddedTable s

                let pipelineR =
                    Read.required "$" "pipeline" fs
                    |> Result.bind (
                        Read.items "$.pipeline" (fun p step ->
                            DataFrameCodec.decodeTransform step
                            |> Result.mapError (fun e -> sprintf "%s: %A" p e))
                    )

                let paramsR =
                    Read.required "$" "parameters" fs
                    |> Result.bind (parametersOfJson "$.parameters")

                let resultR =
                    Read.required "$" "result" fs |> Result.bind (Read.embeddedTable "$.result")

                let stampR = Read.required "$" "stamp" fs |> Result.bind (stampOfJson "$.stamp")

                sourceR
                |> Result.bind (fun source ->
                    sourcesR
                    |> Result.bind (fun sources ->
                        pipelineR
                        |> Result.bind (fun pipeline ->
                            paramsR
                            |> Result.bind (fun parameters ->
                                resultR
                                |> Result.bind (fun result ->
                                    stampR
                                    |> Result.map (fun stamp ->
                                        { Source = source
                                          Sources = sources
                                          Pipeline = pipeline
                                          Parameters = parameters
                                          Result = result
                                          Stamp = stamp }))))))))

    parsed |> Result.mapError RecipeFailure.InvalidFormat

/// Decode a `Recipe` from JSON text.
let decode (text: string) : Result<Recipe, RecipeFailure> =
    match Json.parse text with
    | Error err -> Error(RecipeFailure.InvalidFormat err)
    | Ok jv -> ofJson jv

// ─── Verification ────────────────────────────────────────────────────────────

let private checkStamp (expectedSpecHash: string option) (recipe: Recipe) : Result<unit, RecipeFailure> =
    let s = recipe.Stamp

    if s.EvaluatorVersion <> evaluatorVersion then
        Error(
            RecipeFailure.Stamp(sprintf "evaluatorVersion '%s' does not match '%s'" s.EvaluatorVersion evaluatorVersion)
        )
    elif not (List.contains s.LoweringVersion recognisedLoweringVersions) then
        Error(
            RecipeFailure.Stamp(
                sprintf
                    "loweringVersion '%s' is not one of %s"
                    s.LoweringVersion
                    (String.concat ", " recognisedLoweringVersions)
            )
        )
    elif not (isSha256Digest s.SpecHash) then
        Error(
            RecipeFailure.Stamp(sprintf "specHash '%s' is not a canonical sha256:<64 lowercase hex> digest" s.SpecHash)
        )
    elif not (isSha256Digest s.PipelineHash) then
        Error(
            RecipeFailure.Stamp(
                sprintf "pipelineHash '%s' is not a canonical sha256:<64 lowercase hex> digest" s.PipelineHash
            )
        )
    else
        match s.SourceFingerprint with
        | Some fp when not (isSha256Digest fp) ->
            Error(
                RecipeFailure.Stamp(
                    sprintf "sourceFingerprint '%s' is not a canonical sha256:<64 lowercase hex> digest" fp
                )
            )
        | Some _ when Option.isNone recipe.Source ->
            Error(RecipeFailure.Stamp "stamp carries sourceFingerprint, but source rows are absent")
        | None when Option.isSome recipe.Source ->
            Error(RecipeFailure.Stamp "source rows are present, but stamp omits sourceFingerprint")
        | None when not (Map.isEmpty recipe.Sources) ->
            Error(
                RecipeFailure.Stamp "secondary sources are present, but primary source and sourceFingerprint are absent"
            )
        | _ ->
            match expectedSpecHash with
            | Some expected when s.SpecHash <> expected ->
                Error(
                    RecipeFailure.Stamp(
                        sprintf "specHash '%s' does not match expected figure specHash '%s'" s.SpecHash expected
                    )
                )
            | _ -> Ok()

/// Verify a decoded `Recipe` using the caller-supplied `evaluate` function,
/// optionally holding `stamp.specHash` against an `expectedSpecHash` from a
/// figure node (D103, Phase 2539).
///
/// Hosts using the pinned reference evaluator call `Fuaran.UI.RecipeEval.verifyAgainst`
/// (from the opt-in `Fuaran.UI.Query` package).
let verifyAgainstWith
    (evaluate: Derivation.PipelineEvaluator)
    (expectedSpecHash: string option)
    (recipe: Recipe)
    : Result<unit, RecipeFailure> =
    match checkStamp expectedSpecHash recipe with
    | Error failure -> Error failure
    | Ok() ->
        let actualPipelineHash = pipelineHashOf recipe.Pipeline recipe.Parameters

        if actualPipelineHash <> recipe.Stamp.PipelineHash then
            Error(
                RecipeFailure.Pipeline(
                    sprintf
                        "pipeline or parameters were altered (computed %s, stamp states %s)"
                        actualPipelineHash
                        recipe.Stamp.PipelineHash
                )
            )
        else
            match recipe.Source, recipe.Stamp.SourceFingerprint with
            | None, _ ->
                Error(
                    RecipeFailure.UndisclosedSource
                        "this recipe carries result rows only (its host-resolved source rows were not disclosed)"
                )
            | Some sourceTable, Some statedSourceFp ->
                let actualSourceFp = sourceFingerprintOf sourceTable recipe.Sources

                if actualSourceFp <> statedSourceFp then
                    Error(
                        RecipeFailure.Source(
                            sprintf
                                "source rows were altered (computed %s, stamp states %s)"
                                actualSourceFp
                                statedSourceFp
                        )
                    )
                else
                    let effective =
                        Derivation.effectivePipeline recipe.Parameters.Lists recipe.Parameters.Unbound recipe.Pipeline

                    let missingRef =
                        referencedNames effective
                        |> List.tryFind (fun name -> not (Map.containsKey name recipe.Sources))

                    match missingRef with
                    | Some name ->
                        Error(
                            RecipeFailure.UndisclosedSource(
                                sprintf "referenced source '%s' is not disclosed in 'sources'" name
                            )
                        )
                    | None ->
                        let resolver name =
                            match Map.tryFind name recipe.Sources with
                            | Some t -> Ok t
                            | None -> Derivation.noResolve name

                        match evaluate resolver recipe.Parameters.Env effective sourceTable with
                        | Error msg ->
                            Error(RecipeFailure.Pipeline("reference evaluation refused the pipeline: " + msg))
                        | Ok recomputed ->
                            let actualBytes =
                                canonical (ColumnCodec.encodeJson (DataSource.Embedded recomputed))

                            let statedBytes =
                                canonical (ColumnCodec.encodeJson (DataSource.Embedded recipe.Result))

                            if actualBytes <> statedBytes then
                                Error(
                                    RecipeFailure.Result(
                                        sprintf
                                            "re-evaluated pipeline produced %d row(s) whose canonical table differs from stated result (%d row(s))"
                                            (Table.rowCount recomputed)
                                            (Table.rowCount recipe.Result)
                                    )
                                )
                            else
                                Ok()
            | Some _, None -> Error(RecipeFailure.Stamp "source rows are present, but stamp omits sourceFingerprint")

/// Verify a decoded `Recipe` by re-evaluating its pipeline through `evaluate` (D103, Phase 2539).
let verifyWith (evaluate: Derivation.PipelineEvaluator) (recipe: Recipe) : Result<unit, RecipeFailure> =
    verifyAgainstWith evaluate None recipe

/// Decode and verify a JSON recipe document through `evaluate`, optionally
/// checking `expectedSpecHash` (Phase 2539).
let verifyTextAgainstWith
    (evaluate: Derivation.PipelineEvaluator)
    (expectedSpecHash: string option)
    (text: string)
    : Result<Recipe, RecipeFailure> =
    decode text
    |> Result.bind (fun recipe ->
        verifyAgainstWith evaluate expectedSpecHash recipe
        |> Result.map (fun () -> recipe))

/// Decode and verify a JSON recipe document through `evaluate` (Phase 2539).
let verifyTextWith (evaluate: Derivation.PipelineEvaluator) (text: string) : Result<Recipe, RecipeFailure> =
    verifyTextAgainstWith evaluate None text
