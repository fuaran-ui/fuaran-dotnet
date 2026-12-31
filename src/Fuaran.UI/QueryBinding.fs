module Fuaran.UI.QueryBinding

// ============================================================================
//  Query-result schema → Binding<'T> typed-thread check (Phase 323).
//
//  "The query result schema *is* the UI contract." A query column typed
//  `string` must not be bound into a numeric UI sink (a Metric, a chart
//  Y-series, a numeric axis); the mismatch is a typed, named defect surfaced
//  *before render*. An AI can lie in prose — it must not be able to emit a
//  chart that plots a `string` column on a numeric scale.
//
//  RUNTIME, NOT STATIC (the de-risked design pivot — Phase 323).
//  The phase prose first imagined a "default-deny validator rule". But
//  `Fuaran.UI.Validator` is a *static* F# AST walker over source files (FCS):
//  it cannot see a runtime query schema, and does not need to for the static
//  case — F#'s own type system already enforces `Binding<float> ≠ string` at
//  compile time (a `Binding.Query "x" _.amount` only type-checks if `.amount`
//  is a float). The real gap is a column type known **only when a dynamic
//  query resolves at runtime**. So this is a runtime relation in `Fuaran.UI`:
//  a pure `ColumnType → BindingSinkClass` compatibility function + a runtime
//  check that, given a resolved query `Schema` and a `Node` tree's query-bound
//  slots, returns typed defects. No `*Check.fs` AST walker.
//
//  SCOPE / SCHEMA MODEL. `check schema node` validates every query-bound
//  *column reference* in `node` against ONE resolved query result `Schema`
//  (`Fuaran.Core.Schema` = `(name * ColumnType) list`). The references it reads:
//   - a scalar `Binding.Query(name, _)` sitting in a typed sink slot — here the
//     binding's `name` is resolved as the column key in `schema` (the typed
//     accessor `obj -> 'T` is an opaque closure the runtime cannot introspect,
//     so the *named* query/column is the addressable handle the schema keys on);
//   - a `NodeKind.Chart` whose `Source` is itself a `Binding.Query` — its
//     `XField` (axis) and each `YField` (series) name columns of that query's
//     result, checked directly as column strings.
//  A multi-query dashboard calls `check` once per (query-scoped subtree, schema).
//
//  DEFAULT-DENY BY SHAPE (FGP 3). A binding that references a column ABSENT
//  from the schema is a defect, not a silent pass; an unknown `ColumnType` ×
//  sink pairing is incompatible (`false`), never assumed-safe.
//
//  FABLE + .NET PARITY (FGP 4). FSharp.Core + `Fuaran.Core.Column` only — no
//  `System.*` that breaks Fable, no reflection, no `obj` peek-through. The
//  relation runs byte-identically under both pipelines, exactly like
//  `PreEmitValidate`.
//
//  AI-RECOVERY DISCIPLINE (§4d). Each `Defect` carries a stable `Code`
//  (FUARAN066 / FUARAN067), the offending node + column, and recovery fields
//  (`AvailableFields` + `Remedy`) in the tier's one finding shape,
//  `PreEmitValidate.Finding` — the shape `Fuaran.UI.Validator`'s findings are
//  (Phase 2312; until then this module defined a third copy of it).
// ============================================================================

open Fuaran.UI.Types
open Fuaran.Core

/// The scalar *class* a query-bindable UI sink accepts. The taxonomy IS the
/// relation: each query-bindable slot in the typed tree (`Types.fs`) maps to
/// exactly one class, fixed by the slot's position — a `Metric.Source` is
/// `Numeric`, a chart's Y series is `Numeric`, and so on. The one slot whose
/// class also reads its node is a chart's `XField` (`chartXClass`). Closed by intent
/// (a new class is an additive case, never an open extension point).
[<RequireQualifiedAccess>]
type BindingSinkClass =
    /// Plots / measures on a numeric scale — Metric value + trend, LabelValueRow
    /// value, Progress fraction, Sparkline series, chart Y-series, numeric form
    /// fields. Accepts `int` / `float` / `decimal` columns only.
    | Numeric
    /// Reads a point in time — a time axis, a date filter, a date/time field.
    /// Accepts `date` / `timestamp` columns.
    | Temporal
    /// A label / grouping / facet / category axis. Accepts `string` (and a
    /// `date` / `timestamp` rendered *as a label*).
    | Categorical
    /// A toggle / flag. Accepts `bool` columns only.
    | Boolean

module BindingSinkClass =

    /// A short human name for a sink class (for defect messages).
    let label (s: BindingSinkClass) : string =
        match s with
        | BindingSinkClass.Numeric -> "numeric"
        | BindingSinkClass.Temporal -> "temporal"
        | BindingSinkClass.Categorical -> "categorical"
        | BindingSinkClass.Boolean -> "boolean"

/// The single source of truth for query-column-type ↔ sink compatibility.
/// Pure, total, and DEFAULT-DENY: every pairing not explicitly allowed is
/// `false` (the trailing wildcard), so an unknown / future pairing is treated
/// as incompatible rather than silently accepted (FGP 3).
///
///   numeric sink   ← int | float | decimal   (an exact decimal is a number; Phase 2006)
///   temporal sink  ← date | timestamp
///   categorical    ← string | date | timestamp | int64   (each renders as a label)
///   boolean sink   ← bool
///
/// A 64-bit integer column (Fuaran.Core 0.48.0) is named on every sink rather than
/// left to the wildcard. It renders exactly, as its digits, so it is a label; it is
/// not a numeric sink's, because those read a float and an int64 is never read
/// through one unless a pipeline casts it.
let compatible (col: ColumnType) (sink: BindingSinkClass) : bool =
    match col, sink with
    | Int64Type, BindingSinkClass.Categorical -> true
    | Int64Type, (BindingSinkClass.Numeric | BindingSinkClass.Temporal | BindingSinkClass.Boolean) -> false
    | IntType, BindingSinkClass.Numeric -> true
    | FloatType, BindingSinkClass.Numeric -> true
    | DecimalType, BindingSinkClass.Numeric -> true
    | DateType, BindingSinkClass.Temporal -> true
    | TimestampType _, BindingSinkClass.Temporal -> true
    | StringType, BindingSinkClass.Categorical -> true
    | DateType, BindingSinkClass.Categorical -> true
    | TimestampType _, BindingSinkClass.Categorical -> true
    | BoolType, BindingSinkClass.Boolean -> true
    | _ -> false

/// The column types a sink accepts — the closed-set companion to `compatible`,
/// derived from it (one source of truth) over `ColumnType.all`.
let compatibleColumnTypes (sink: BindingSinkClass) : ColumnType list =
    ColumnType.all |> List.filter (fun t -> compatible t sink)

/// A query-bound column reference discovered in a tree: the column name the
/// binding addresses, the sink class its slot fixes, and the host node's id
/// (for the defect's location). Surfaced by `queryBoundRefs`; consumed by
/// `check`.
type QueryBoundRef =
    { Column: string
      Sink: BindingSinkClass
      NodeId: string }

/// A typed query-binding defect, in the tier's one finding shape
/// (`PreEmitValidate.Finding`, Phase 2312) located at the query-bound reference
/// it judged — the node, the column and the sink class. `Remedy` is the repair
/// suggestion and `AvailableFields` the §4d AI-recovery hint: for a mismatch, the
/// schema columns that WOULD type-check into this sink; for an absent column, the
/// schema columns that exist. `PreEmitValidate.Finding.toCore` lowers it to Core.
type Defect = PreEmitValidate.Finding<QueryBoundRef>

/// **FUARAN066 (Error)** — a query column is bound into a sink whose scalar
/// class it is not compatible with (e.g. a `string` column into a `numeric`
/// Metric / chart-Y). Read from the code registry (`PreEmitValidate.FindingCodes`).
let TypeMismatchCode = PreEmitValidate.FindingCodes.queryColumnTypeMismatch.Code

/// **FUARAN067 (Error)** — a query-bound slot references a column ABSENT from
/// the resolved schema (default-deny by shape, FGP 3 — an unresolved column is
/// a defect, not a silent pass). Read from the code registry.
let ColumnAbsentCode = PreEmitValidate.FindingCodes.queryColumnAbsent.Code

// ─── Query-bound-ref extraction (the walk) ──────────────────────────────────
//
// Mirrors `PreEmitValidate.validate`'s depth-first pre-order walk over
// `Node<'Msg>.Kind` — direct pattern match, no reflection, Fable-clean. Each
// query-bindable sink slot contributes a `QueryBoundRef` tagged with the sink
// class its *position* fixes; non-query bindings (Static / State / Filter / …)
// contribute nothing.
//
// Sinks covered (the taxonomy from Types.fs):
//   Numeric     — Metric.Source, Metric.Trend, LabelValueRow.Source,
//                 Progress.Fraction, Sparkline.Source, chart YFields, a
//                 scatter's XField, form Number / RangedNumber values.
//   Temporal    — form Date field value, a temporal chart's XField.
//   Categorical — any other chart's XField (axis), form Text / TextArea / Choice /
//                 SegmentedChoice values.
//   Boolean     — form Checkbox value.
//
// Deliberately NOT covered (documented): `TextSource.Bound` label sinks (any
// column renders as a label string — universally compatible, no restrictive
// class to enforce) and the `Disabled : Binding<bool> option` slots on
// Button / Select / Form / FileUpload (rarely query-bound). See roadmap
// TIDY-UP if the Disabled coverage is later wanted.

/// The query name a binding addresses, or `None` for a non-query binding.
/// Generic over `'T`, so it reads any typed sink slot uniformly.
let private queryRef (b: Binding<'T>) : string option =
    match b with
    | Binding.Query(name, _, _) -> Some name
    | _ -> None

/// The sink class of a chart's X field, by chart kind, agreeing with the
/// validator's grounding rules on the same field. A time scale (`XScale =
/// Temporal` or `Instant`) reads its X as dates, on any kind (FUARAN097). A
/// scatter otherwise plots X on a numeric scale, and a histogram's X is where
/// each bin starts (FUARAN087). Every other kind lays X out as a category.
///
/// Phase 2042: X was `Categorical` on every kind, so a scatter over a float X
/// raised FUARAN066 here while FUARAN087 required exactly that float. One
/// asymmetry remains, and it is a stricter answer, never a looser one: a bool X
/// on a scatter. FUARAN087 coerces bool to 1/0, but this table's numeric class
/// admits int and float only, as it does for every numeric sink.
let chartXClass (spec: ChartSpec<'Msg>) : BindingSinkClass =
    match spec.XScale, spec.Kind with
    | Some(ChartXScale.Temporal | ChartXScale.Instant), _ -> BindingSinkClass.Temporal
    | _, (ChartKind.Scatter | ChartKind.Histogram | ChartKind.CorrespondenceMap) -> BindingSinkClass.Numeric
    | _ -> BindingSinkClass.Categorical

/// The sink class of one of a chart's `yFields` (Phase 3130, D95): a number, but for the
/// node a flow goes to, which is a name, and a range bar's ends on an axis of dates.
let chartYClass (spec: ChartSpec<'Msg>) (field: string) : BindingSinkClass =
    match spec.Kind, spec.YFields with
    | ChartKind.Sankey, first :: _ when first = field -> BindingSinkClass.Categorical
    | _ when ChartMarks.onTime spec -> BindingSinkClass.Temporal
    | _ -> BindingSinkClass.Numeric

let private queryBoundRefsOfNode (n: Node<'Msg>) : QueryBoundRef list =
    // `Node.Id` is a bare string since the swap.
    let nid = n.Id
    let acc = ResizeArray<QueryBoundRef>()

    let add (sink: BindingSinkClass) (b: Binding<'T>) =
        match queryRef b with
        | Some col ->
            acc.Add
                { Column = col
                  Sink = sink
                  NodeId = nid }
        | None -> ()

    let addOpt (sink: BindingSinkClass) (b: Binding<'T> option) =
        match b with
        | Some binding -> add sink binding
        | None -> ()

    // This walk was already selective (each category ended in `| _ -> ()`), so
    // the flat form keeps the same posture: named sinks, then a catch-all.
    match n.Kind with
    | NodeKind.Metric spec ->
        add BindingSinkClass.Numeric spec.Value
        addOpt BindingSinkClass.Numeric spec.Trend

        for c in spec.Comparisons do
            add BindingSinkClass.Numeric c.Value
    | NodeKind.LabelValueRow spec -> add BindingSinkClass.Numeric spec.Value
    | NodeKind.Progress spec -> add BindingSinkClass.Numeric spec.Fraction
    | NodeKind.Sparkline spec -> add BindingSinkClass.Numeric spec.Source
    | NodeKind.Chart spec ->
        // The axis/series field names resolve against the schema only when
        // the chart's data IS the resolved query (Source = Binding.Query).
        // A static / transform-sourced chart names columns of a different
        // source the passed schema does not describe — skip it.
        match spec.Source with
        | Binding.Query _ ->
            acc.Add
                { Column = spec.XField
                  Sink = chartXClass spec
                  NodeId = nid }

            for yf in ChartColumns.series spec do
                acc.Add
                    { Column = yf
                      Sink = chartYClass spec yf
                      NodeId = nid }
        | _ -> ()
    | NodeKind.Form spec ->
        // Value slots are OPTIONS since Phase 596 (the symmetric auto-bind):
        // an omitted slot binds `$state.<field id>` — never a query column —
        // so an absent value contributes no query-bound ref to the walk.
        for field in spec.Fields do
            match field.Kind with
            | FormFieldKind.Number(value, _) -> addOpt BindingSinkClass.Numeric value
            | FormFieldKind.RangedNumber(value, _, _, _, _) -> addOpt BindingSinkClass.Numeric value
            | FormFieldKind.Range(value, _, _, _, _) -> addOpt BindingSinkClass.Numeric value
            | FormFieldKind.Checkbox(value, _) -> addOpt BindingSinkClass.Boolean value
            | FormFieldKind.Toggle(value, _) -> addOpt BindingSinkClass.Boolean value
            | FormFieldKind.DateTime(value, _, _, _, _, _) -> addOpt BindingSinkClass.Temporal value
            | FormFieldKind.DateTimeRange(value, _, _, _, _, _) -> addOpt BindingSinkClass.Temporal value
            | FormFieldKind.Text(value, _) -> addOpt BindingSinkClass.Categorical value
            | FormFieldKind.TextArea(value, _, _) -> addOpt BindingSinkClass.Categorical value
            | FormFieldKind.Choice(_, value, _) -> addOpt BindingSinkClass.Categorical value
            | FormFieldKind.SegmentedChoice(_, value, _, _) -> addOpt BindingSinkClass.Categorical value
            | FormFieldKind.Combobox(_, _, _, value) -> addOpt BindingSinkClass.Categorical value
            // Phase 1130 — a rating IS a number (the query-bound case is an
            // average), and a hex colour is a categorical string.
            | FormFieldKind.Rating(_, _, _, value) -> addOpt BindingSinkClass.Numeric value
            | FormFieldKind.Color(_, value) -> addOpt BindingSinkClass.Categorical value
            // Phase 1121 — a token LIST contributes no query-bound ref, and the
            // silence is a statement rather than an omission. Every class in
            // this taxonomy names a SCALAR column type, and the compatibility
            // table is default-deny: a `string` column is not a `string list`,
            // so calling this `Categorical` would assert a pairing that is
            // false and would then be checked as though it were true. The
            // `Select.values` multi-select slot — the same `Binding<string
            // list>` since Phase 291 — is walked the same way, which is to say
            // not at all. Widening the taxonomy to carry a list class is a
            // separate question with a separate table to fill in.
            | FormFieldKind.Tokens _ -> ()
            // Phase 2755 — a knot list is a list of PAIRS, and no class in
            // this scalar taxonomy names it, for the reason `Tokens` records.
            | FormFieldKind.Curve _ -> ()
            // Phase 3180 (D81) — a slider carries a scalar number.
            | FormFieldKind.Slider(_, _, _, _, _, value) -> addOpt BindingSinkClass.Numeric value
    | _ -> ()

    List.ofSeq acc

/// The one walk both checks read: every node at the kind-held reach, depth-first
/// pre-order, beside the query-bound references its own slots hold.
let private refsByNode (node: Node<'Msg>) : (Node<'Msg> * QueryBoundRef list) list =
    let acc = ResizeArray<Node<'Msg> * QueryBoundRef list>()

    let rec walk (n: Node<'Msg>) =
        acc.Add((n, queryBoundRefsOfNode n))

        // The tier's one enumeration, at the kind-held reach: container
        // children, both error-boundary arms, every switch case and its
        // default, a fragment declaration's body. `Mount` (§4o) is an opaque
        // isolation boundary — the guest carries its own scoped query coverage
        // in its own scope, so host-level collection stops there, as it does at
        // a `FragmentRef`: the kind-held reach includes no slot argument.
        NodeChildren.children NodeChildren.Reach.kindHeld n |> List.iter walk

    walk node
    List.ofSeq acc

/// Walk `node` (depth-first, pre-order) and surface every query-bound column
/// reference, each tagged with the sink class its slot fixes. Descends through
/// `NodeChildren.Reach.kindHeld`, so coverage tracks the tree shape.
let queryBoundRefs (node: Node<'Msg>) : QueryBoundRef list = refsByNode node |> List.collect snd

// ─── The check ───────────────────────────────────────────────────────────────

let private columnNames (schema: Schema) : string list = schema |> List.map _.Name

let private mismatchDefect (schema: Schema) (colType: ColumnType) (r: QueryBoundRef) : Defect =
    let compatibleCols =
        schema |> List.filter (fun f -> compatible f.Type r.Sink) |> List.map _.Name

    let suggestion =
        match compatibleCols with
        | [] ->
            Some(
                sprintf
                    "no column in the resolved schema is %s-compatible — bind a %s column or change the sink"
                    (BindingSinkClass.label r.Sink)
                    (BindingSinkClass.label r.Sink)
            )
        | first :: _ ->
            Some(sprintf "bind a %s-compatible column instead, e.g. '%s'" (BindingSinkClass.label r.Sink) first)

    PreEmitValidate.Finding.create
        PreEmitValidate.FindingCodes.queryColumnTypeMismatch
        r
        (sprintf
            "column '%s' is typed %s but is bound into a %s sink (incompatible)"
            r.Column
            (ColumnType.tag colType)
            (BindingSinkClass.label r.Sink))
    |> PreEmitValidate.Finding.withRecovery compatibleCols suggestion

let private absentDefect (schema: Schema) (r: QueryBoundRef) : Defect =
    let available = columnNames schema

    let suggestion =
        match available with
        | [] -> Some "the resolved schema has no columns — the query returned no schema"
        | first :: _ -> Some(sprintf "bind a column that exists in the schema, e.g. '%s'" first)

    PreEmitValidate.Finding.create
        PreEmitValidate.FindingCodes.queryColumnAbsent
        r
        (sprintf
            "column '%s' is bound into a %s sink but is absent from the resolved query schema"
            r.Column
            (BindingSinkClass.label r.Sink))
    |> PreEmitValidate.Finding.withRecovery available suggestion

/// Check every query-bound column reference in `node` against the resolved
/// query result `schema`. Returns `[]` when every binding types cleanly, else
/// one `Defect` per incompatible / absent binding (NOT short-circuited — every
/// defect surfaces so the AI repairs the whole tree in one turn).
///
/// SCHEMA-ONLY (no-rows) TYPING. The check reads only the schema's
/// fields (`Name`, `Type`) — never any row data — so it types a complete
/// dashboard against a schema with **zero rows** (the privacy-mode path,
/// Phase 324). A schema-only fetch is sufficient to prove the UI contract.
let private judge (schema: Schema) (r: QueryBoundRef) : Defect option =
    match schema |> List.tryFind (fun f -> f.Name = r.Column) with
    | None -> Some(absentDefect schema r)
    | Some f ->
        if compatible f.Type r.Sink then
            None
        else
            Some(mismatchDefect schema f.Type r)

let check (schema: Schema) (node: Node<'Msg>) : Defect list =
    queryBoundRefs node |> List.choose (judge schema)

/// The query that sources a reference: a chart's axis and series name columns
/// of the chart's own `Source` query; every other reference IS its query (the
/// scalar convention above — the binding's name is the column key).
let private sourceOf (n: Node<'Msg>) (r: QueryBoundRef) : string =
    match n.Kind with
    | NodeKind.Chart spec ->
        match spec.Source with
        | Binding.Query(name, _, _) -> name
        | _ -> r.Column
    | _ -> r.Column

/// Check a tree whose query-bound references read SEVERAL queries — a page
/// document's tree, whose sources each name a request (Phase 2522) — holding
/// each reference to the schema of the query that sources it: a chart's axis and
/// series to its `Source` query's schema, a scalar sink to its own query's. One
/// call replaces a `check` per query-scoped subtree, which a page cannot supply:
/// its sources sit side by side, not in subtrees of their own.
///
/// `schemas` maps a query name to its resolved schema. A reference whose query
/// has NO entry is not judged here — an unresolved request is the host's
/// refusal to render that source, reported where it resolves, not a column
/// fault — so a caller passes every query it resolved.
let checkSources (schemas: Map<string, Schema>) (node: Node<'Msg>) : Defect list =
    refsByNode node
    |> List.collect (fun (n, refs) ->
        refs
        |> List.choose (fun r ->
            match Map.tryFind (sourceOf n r) schemas with
            | Some schema -> judge schema r
            | None -> None))
