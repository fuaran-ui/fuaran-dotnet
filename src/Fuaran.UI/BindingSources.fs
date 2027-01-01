namespace Fuaran.UI

// ============================================================================
//  Fuaran — the canonical binding-source record (Phase 213).
//
//  The data-only shape a host furnishes so a `Binding<'T>` can be resolved:
//  query results, module state, filters, selections, the computed-context
//  seed, the i18n catalog + resolver, the ambient locale, the capability
//  invoker, and the host-furnished instant. NO resolver logic lives here —
//  `Fuaran.UI.Renderer.BindingResolver` owns resolution, and
//  `Fuaran.UI.AiTools.BindingProbe` owns the introspection probe.
//
//  WHY IT LIVES HERE. It used to live in the renderer, and `Fuaran.UI.AiTools`
//  hand-duplicated it as `BindingProbeSources` because AiTools must stay free
//  of the renderer (Feliz / Fable / browser substrate the orchestrator does not
//  want). The duplicate drifted: it never gained `Locale` (Phase 102), nor
//  `Now` (Phase 765), `CapabilityInvoker` (Phase 283), `ComputedContext`
//  (Phase 137) or `I18nResolver` — so the introspection surface could not carry
//  what the renderer resolves against, and the AI tool the orchestrator trusts
//  could disagree with the rendered UI. `Fuaran.UI` is the one package BOTH
//  already depend on and is FSharp.Core-only, so promoting the record here
//  breaks the cycle without pulling the renderer into AiTools.
//
//  Both old spellings are preserved as type abbreviations at their original
//  locations, so no consumer's `BindingResolver.BindingSources` annotation or
//  `BindingResolver.empty` call site changes.
//
//  ADDING A FIELD: add it HERE and nowhere else. The drift guard in
//  `Fuaran.UI.AiTools.Tests/BindingSourcesDriftTests.fs` fails if the
//  introspection source shape and the renderer's resolver shape ever become
//  two types again.
// ============================================================================

open Fuaran.Core
open Fuaran.UI.Types

/// A session-held store of PRIMED live-`Transform` evaluations — the seam the
/// renderer's `TransformSource.Live` arm consults before evaluating a pipeline
/// in full (Phase 1586), and since Phase 1761 its `TransformSource.Data` arm
/// too. Either arm hands it the pipeline CLOSED over its bound params (every
/// bound scalar substituted as a literal), so the empty-environment promise
/// below covers a parameterised site as well.
///
/// WHY THE INTERFACE IS HERE AND THE IMPLEMENTATION IS NOT. The store needs
/// somewhere to keep primed state BETWEEN renders, and the render path has
/// nowhere: a resolver call is a pure function of the sources it is handed, by
/// design and worth keeping. Whatever holds a session holds the store — a tier
/// two packages above this one — so the SEAM is declared here, where
/// `BindingSources` can name it, and the implementation stays where the session
/// is. Typed over `Fuaran.Compute.DataFrame` alone, which this package already
/// references for `Binding.Transform`, so declaring it adds no dependency.
///
/// WHAT AN IMPLEMENTATION MUST PROMISE, AND WHAT IT NEED NOT. It must promise
/// exactly ONE thing: the table it returns is the table a full evaluation of
/// `pipeline` over `source` produces, in the empty environment. It need NOT
/// promise to have done less work — a store that evaluated everything on every
/// call is a correct (if pointless) implementation, and that is deliberate: it
/// makes the seam's contract checkable by comparing two renders rather than by
/// trusting a counter.
///
/// THE SITE KEY IS AN IDENTITY, NOT AN ADDRESS. `site` identifies one READER —
/// two grids over one state key are two sites with two pipelines, and one grid
/// keeps its primed state across every edit to that key. Because the promise
/// above is stated over `source` and not over the state, a store may key
/// however it likes and two readers COLLIDING on one key costs recomputation
/// and never correctness. The renderer's own derivation is
/// [[BindingWalk.liveSiteKey]].
///
/// ROW IDENTITY IS THE STORE'S, NOT THE CALLER'S. Nothing in a rendered tree
/// declares which column identifies a row, so the renderer has no such
/// declaration to pass and would have to guess one. A store that wants to
/// restrict its recomputation takes the declaration from whoever constructed it
/// — the host that knows its own data — and one that has none evaluates in full
/// and is still correct.
type ILiveTransformStore =
    /// Evaluate `pipeline` over `source` for the reader identified by `site`,
    /// reusing and updating whatever primed state the store holds for it.
    abstract Evaluate:
        site: string * pipeline: Fuaran.Compute.Transform list * source: Fuaran.Core.Table ->
            Result<Fuaran.Core.Table, string>

/// Optional base class for an [[ILiveTransformStore]] that accepts a
/// `Fuaran.Compute.Prepared` source directly (Phase 2820), preserving
/// `PreparedSources` (Phase 1890) and `PreparedEdit` across the resolver
/// boundary instead of dropping back to `DataFrame.toTable`.
///
/// An abstract CLASS rather than a second interface for the Fable reason
/// `RefreshMarksStore` takes: the resolver discovers it by a type test on the
/// `ILiveTransformStore` it was handed, and a type test against an interface
/// does not survive Fable, whereas a class test (`instanceof`) does.
///
/// Existing `ILiveTransformStore` implementations are untouched and continue
/// to dispatch through `Evaluate`. `TryEvaluatePrepared` defaults to `None` so
/// a subclass that derives from this base only for a sibling capability (such
/// as `RefreshMarksStore`) stays source-compatible without overriding it.
[<AbstractClass>]
type PreparedLiveTransformStore() =
    /// Evaluate `pipeline` over the prepared `source` for the reader identified
    /// by `site`, reusing and updating whatever primed state the store holds for
    /// it. Return `None` to fall back to `ILiveTransformStore.Evaluate`.
    abstract TryEvaluatePrepared:
        site: string * pipeline: Fuaran.Compute.Transform list * source: Fuaran.Compute.Prepared ->
            Result<Fuaran.Core.Table, string> option

    default _.TryEvaluatePrepared(_, _, _) = None

/// Data sources the renderer consults when it encounters a binding.
/// Consumers (consumer apps, a future AI consumer) provide
/// their own implementation; session 3a ships only the in-memory variant.
type BindingSources =
    {
        /// Resolved query results keyed by the binding's `name`.  The stored
        /// value is the `'result` the author's `binding.query` accessor was
        /// declared against — the resolver hands it to the accessor as-is via
        /// the obj-erasure closure.
        QueryResults: Map<string, obj>
        /// Module-level state, keyed by `binding.state`'s `key`.
        State: Map<string, obj>
        /// Active filter values, keyed by `binding.filter`'s `name`.
        Filters: Map<string, obj>
        /// Selection state keyed by `NodeId` — e.g. the currently-selected row
        /// in a Grid is stored under the Grid's NodeId.
        Selections: Map<NodeId, obj>
        /// Seed `BindingContext` for `Binding.Computed`. Phase 137: the
        /// resolver projects the live `State` bag (above) into the context it
        /// hands the closure, so a `Computed` closure reads state via
        /// `ctx.TryGetState<'T> key` with no extra wiring. This field lets a
        /// consumer inject *additional* keys not in `State`; live `State` wins
        /// on a key clash. Defaults to `BindingContext.empty`.
        ComputedContext: BindingContext
        /// i18n catalog — keys map to localised strings. Session 3b's
        /// `TextSource.I18n` resolver substitutes `{argName}` placeholders in
        /// the localised string with values from the `TextSource.I18n` args map
        /// — each of which is a `Binding<JVal>` since Phase 1661, so an argument
        /// may read the same slot the surrounding page does; a literal argument
        /// substitutes exactly the characters it always did.
        /// Empty map ⇒ the renderer falls back to a `[i18n:key]` debug
        /// placeholder so missing-translation cases stay loud (same
        /// behaviour as session 3a). `Binding.I18n` uses
        /// `I18nResolver` (below) instead — the map remains for `TextSource.I18n`
        /// backward compat.
        I18n: Map<string, string>
        /// `II18nResolver` for `Binding.I18n` resolution. Default
        /// is `passthroughI18nResolver` (every key → `[i18n:<key>]`). Apps
        /// override by replacing this field on the `BindingSources` record.
        I18nResolver: II18nResolver
        /// Ambient locale (BCP-47 tag) the host supplies for
        /// `Binding.Format` resolution when the binding's `LocaleSource` is
        /// `Ambient` (Phase 102 — the 12.I locale source). Default is the
        /// empty string, the identity-default meaning "use the runtime default
        /// locale" (`Intl` with `undefined` / .NET `InvariantCulture`). A
        /// data-heavy app lifts its global locale toggle into
        /// this field so every `Binding.Format` re-renders against the chosen
        /// locale. `LocaleSource.Explicit` bypasses this and pins its own tag.
        Locale: string
        /// Host capability invoker (Phase 283 — the Compute layer). Given a `Binding.Invoke`'s
        /// `capabilityId` + scalar `(addr, value)` args, returns the current `Deferred<obj>`
        /// resolution of the invocation. The default returns `Pending` (the node shows its
        /// `onLoading` subtree); a real host — the `Fuaran.UI.AiTools` capability registry + its
        /// dispatch/replay loop — replaces this to validate args against the capability's
        /// `Signature`, run the host body, and journal non-deterministic results through the
        /// determinism-capture seam.
        CapabilityInvoker: string -> (string * string) list -> Deferred<obj>
        /// The current instant the host furnishes for `Binding.Now` (Phase 765),
        /// as an **ISO-8601 UTC** string (`2026-08-02T06:59:24Z`).
        ///
        /// The clock lives HERE, in the host — never on the wire and never read
        /// during resolution. That is what keeps a tree a pure value: a replayed
        /// op-stream re-supplies the instant it recorded, so replay reproduces
        /// the original render instead of drifting to whatever "now" means at
        /// replay time. Resolve it ONCE per render pass and hold it for the
        /// whole pass, or two `Now` slots in one tree can disagree.
        ///
        /// The ISO-8601 instant form is deliberate: `Fuaran.Core`'s
        /// `DateDiffDays` reads the leading `YYYY-MM-DD`, so a day-delta against
        /// `Now` composes with **zero** Core change, while the retained time
        /// component leaves finer-grained verbs (relative minutes) possible later
        /// without re-cutting the wire.
        ///
        /// Default is the empty string — "this host furnishes no clock" — which
        /// resolves `NotResolved`, so the node shows its `onLoading`/placeholder
        /// surface. That is deliberately LOUD: a host that forgets to supply the
        /// instant must not silently render a plausible wrong date.
        Now: string
        /// The session-held store of primed `Transform` evaluations (Phase
        /// 1586) the renderer consults before evaluating a
        /// `TransformSource.Live` pipeline in full — and, since Phase 1761, a
        /// `TransformSource.Data` one, which is what lets a filter-chip
        /// dashboard re-render a static chart whose chips did not move without
        /// re-evaluating it.
        ///
        /// `None` — the default, and what every host furnishes until it opts in
        /// — is today's path exactly: every render evaluates the pipeline in
        /// full. Absence is therefore not a degraded mode, which is what makes
        /// the slot additive in behaviour as well as in shape.
        ///
        /// The renderer consults it ONLY where the two evaluations are the same
        /// question. The seam evaluates in the empty environment, so the
        /// renderer hands it the effective pipeline CLOSED over its bound params
        /// (Core's certified substitution law), keyed by that closed pipeline —
        /// a write to a param the pipeline does not read therefore leaves the
        /// key, and the stored answer, where they were. A pipeline with a param
        /// still standing after that (unbound in a `derive`, or a slot param
        /// bound to a cell of the wrong shape) evaluates in full, so its error
        /// is the one it always was. A one-row `Binding.Expr` never consults it.
        LiveTransforms: ILiveTransformStore option
        /// Request parameter name -> the names of the `QueryResults` sources whose
        /// requests depend on it (Phase 2523). A host fills it from the page's
        /// sidecar; this record only carries it.
        ///
        /// When an admitted `SetState` or filter write changes a named parameter,
        /// exactly the sources listed under it are asked again (see
        /// [[BindingSources.reResolve]]); every other source is left where it was.
        /// The empty map — the default — means no source depends on a parameter,
        /// which is today's behaviour exactly: a `Binding.Query` is resolved when
        /// the host fills the record and never re-asked.
        ParameterDependents: Map<string, Set<string>>
        /// Per-source disclosure account (WIRE_FORMAT §32.2, §32.10, D113):
        /// whether nothing was withheld or missing (`Complete`), dynamic chart
        /// marks (`Marks`) for a chart bound to the source, and disclosure notes
        /// (`Notes`) stating what was left out. An absent key means
        /// [[SourceAccount.complete]] (`Complete = true`, `Marks = []`,
        /// `Notes = []`), so `BindingSources.empty` and every source carrying none
        /// of the three pay zero entries.
        SourceAccounts: Map<string, SourceAccount>
    }

/// What a host's answer to a request says it left out or marked beside its
/// rows (WIRE_FORMAT §32.2, §32.10, D113).
and SourceAccount =
    {
        /// `true` when nothing under the request was withheld or missing;
        /// `false` when one or more figures were withheld or missing.
        Complete: bool
        /// Dynamic chart marks for a `Chart` bound to this source.
        Marks: ChartAnnotation list
        /// Host disclosure notes stating what was withheld or missing, verbatim.
        Notes: string list
    }

[<RequireQualifiedAccess; CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module SourceAccount =

    /// The identity disclosure account: nothing left out, no marks, no notes.
    let complete: SourceAccount =
        { Complete = true
          Marks = []
          Notes = [] }

    /// `true` when `account` carries none of `(Complete = false, Marks, Notes)`.
    let isDefault (account: SourceAccount) : bool =
        account.Complete && List.isEmpty account.Marks && List.isEmpty account.Notes

/// One request parameter whose value an admitted action changed (Phase 2523).
/// `Value` is the literal the action carried; `None` when the new value is
/// derived at dispatch (`SetState` with `valueFrom`), in which case the
/// resolver reads it from wherever the host keeps it.
type ParameterChange = { Name: string; Value: JVal option }

/// What a host's resolver answers for one source (Phase 2523, D113): the result
/// it stores under the source's name, the schema of that result when it has one,
/// and what the answer left out or marked (`Complete`, `Marks`, `Notes`).
/// A `None` schema skips the typed check, exactly as a source with no schema does
/// today.
type ResolvedSource =
    { Value: obj
      Schema: Schema option
      Complete: bool
      Marks: ChartAnnotation list
      Notes: string list }

[<RequireQualifiedAccess; CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module ResolvedSource =

    /// A complete answer carrying no schema, no marks and no notes.
    let ofValue (value: obj) : ResolvedSource =
        { Value = value
          Schema = None
          Complete = true
          Marks = []
          Notes = [] }

    /// A complete answer carrying `schema`, no marks and no notes.
    let ofTypedValue (schema: Schema option) (value: obj) : ResolvedSource =
        { Value = value
          Schema = schema
          Complete = true
          Marks = []
          Notes = [] }

    /// Extract the disclosure account carried by `resolved`.
    let account (resolved: ResolvedSource) : SourceAccount =
        { Complete = resolved.Complete
          Marks = resolved.Marks
          Notes = resolved.Notes }

/// A source the resolver refused, or whose result failed the typed check
/// (Phase 2523). It is stored under the source's name in `QueryResults` in place
/// of the value, so the stale value cannot be read back: `BindingResolver`
/// answers a `Binding.Query` over it with an error naming the source and the
/// reason.
type SourceRefusal = { Source: string; Reason: string }

/// One re-resolved source: its name, fresh value and disclosure account, or its
/// named refusal.
type SourceOutcome = Result<string * obj * SourceAccount, SourceRefusal>

/// The host's resolver for a query-bound source: given the parameters that
/// changed and the source's name, the fresh result or the reason it cannot be had.
type SourceResolver = ParameterChange list -> string -> Result<ResolvedSource, string>

/// A batch of parameter changes stamped with the monotonic sequence number of
/// the asking that produced them (Phase 2558). `ParameterChange` itself remains
/// unchanged (additive); the sequence number orders concurrent async askings so
/// out-of-order answers are judged by one newest-wins rule.
type SequencedParameterChange =
    { Sequence: int
      Changes: ParameterChange list }

/// The host's async resolver for a query-bound source (Phase 2558): the
/// Fable-portable async twin of [[SourceResolver]]. Given the parameters that
/// changed and the source's name, the fresh result or the reason it cannot be
/// had.
type SourceResolverAsync = ParameterChange list -> string -> Async<Result<ResolvedSource, string>>

/// Pure newest-wins state for out-of-order re-resolution answers (Phase 2558).
/// One monotonic sequence counter and, per source name, the sequence number of
/// the newest asking that targets it. An answer is admitted for a source if and
/// only if its sequence matches the newest asking recorded for that source; any
/// older answer is discarded and never drawn.
type ReResolutionState =
    { LastSequence: int
      NewestBySource: Map<string, int> }

/// A column a page projection reads (Phase 3014, WIRE_FORMAT §32.10): a field
/// the chart drawing the projection's source names, or that chart's series by
/// its position in the order the chart draws them — the one way to reach a
/// series the source names by its data (a comparison's two dated columns).
[<RequireQualifiedAccess>]
type ProjectionOperand =
    /// The field of this name: the chart's `xField` or one of its `yFields`.
    | Field of name: string
    /// The chart's series at this 0-based position: its `yFields`, or the
    /// series it reads from its rows when `yFields` is empty (Phase 2568).
    | Series of index: int

/// What shape a `pipeline` page projection answers (Phase 3368, WIRE_FORMAT
/// §32.10, D111).
[<RequireQualifiedAccess>]
type ProjectionOutput =
    /// Rows (`Row list`), for a `DataGrid` or other row-sequence reader; empty
    /// is `[]`.
    | Table
    /// One `float`, for a `Metric`'s `value`, `trend` or comparison `value`, a
    /// `LabelValueRow`'s `value`, or a `Format` binding; 0 rows or 1×1 `Null`
    /// answers `Cell.Null` (empty scalar, read as `NotResolved`).
    | Number
    /// One `string`, for a `TextSource.Bound` slot; 0 rows or 1×1 `Null`
    /// answers `Cell.Null` (empty scalar, read as `NotResolved` → `""`).
    | Text

/// What shape a `notes` page projection answers (WIRE_FORMAT §32.10, D113).
[<RequireQualifiedAccess>]
type NotesOutput =
    /// Rows (`Row list`), one `{"note": <string>}` row per note in order; empty
    /// is `[]`.
    | Table
    /// One `string` joining non-empty notes with `"\n"`, or `Cell.Null` when
    /// `Notes` is empty (read as `NotResolved` → `""` in `TextSource.Bound`).
    | Text
    /// One `bool`: `true` when `Notes` holds at least one note, `false` when
    /// `Notes` is empty (for `Node.Visible`).
    | Boolean

/// Normative step vocabulary and deterministic execution budget of a `pipeline`
/// page projection (Phase 3368, WIRE_FORMAT §32.10, D111). Shared by the
/// pre-emit validator (`PreEmitValidate.projectionDefects`) and the evaluator
/// (`PageProjection.evaluatePipeline`) so the static rule and the runtime guard
/// read one definition.
[<RequireQualifiedAccess>]
module ProjectionPipeline =

    /// Maximum steps in a `pipeline` projection (`TransformBudget.defaults.MaxSteps`).
    [<Literal>]
    let MaxSteps = 64

    /// Maximum unpivoted input rows offered to a `pipeline` projection (`TransformBudget.defaults.MaxRows`).
    [<Literal>]
    let MaxRows = 50_000

    /// Maximum `rows * steps` product (`TransformBudget.defaults.MaxRowSteps`).
    [<Literal>]
    let MaxRowSteps = 500_000

    /// The eleven admitted single-source relational `Transform` step `$type`s.
    let admittedVerbs: Set<string> =
        Set.ofList
            [ "define"
              "derive"
              "distinct"
              "filter"
              "groupBy"
              "limit"
              "pivot"
              "project"
              "sort"
              "unpivot"
              "window" ]

    /// The canonical wire `$type` of a `Transform` step, as the reference codec writes it.
    let verbOf (step: Fuaran.Compute.Transform) : string =
        match Fuaran.Compute.DataFrameCodec.encodeTransform step with
        | JObj members ->
            members
            |> List.tryPick (fun (k, v) ->
                match k, v with
                | "$type", JStr tag -> Some tag
                | _ -> None)
            |> Option.defaultValue ""
        | _ -> ""

/// What a page projection states of its source's rows (Phase 3014, Phase 3368).
/// Closed: `sum`, `distinct` and `difference` read through a chart (`Node = Some _`),
/// and `pipeline` runs bounded `Transform` steps over the fixed `(x, series,
/// position, value)` input schema read through no chart (`Node = None`).
[<RequireQualifiedAccess>]
type ProjectionKind =
    /// The total of a numeric column over every row.
    | Sum of operand: ProjectionOperand
    /// The values of a column, each once, in the order the rows hold them.
    | Distinct of operand: ProjectionOperand
    /// Per row, `toward` minus `from`; with `relative`, that change divided by
    /// `from`.
    | Difference of from: ProjectionOperand * toward: ProjectionOperand * relative: bool
    /// A bounded `Transform` pipeline over the source's rows offered under
    /// `(x, series, position, value)`, answering a table, one number or one
    /// text, read through no chart (Phase 3368).
    | Pipeline of steps: Fuaran.Compute.Transform list * output: ProjectionOutput
    /// A request's host disclosure notes projected verbatim as `"note"` rows,
    /// newline-joined text, or a presence boolean, read through no chart (D113).
    | Notes of output: NotesOutput
    /// Whether a request's answer was complete (`negate = false`) or incomplete
    /// (`negate = true`), read through no chart for `Node.Visible` (D113).
    | Complete of negate: bool

/// A value a page states as derived from one of its sources' rows (Phase 3014,
/// Phase 3368): the request whose rows it reads, the optional chart that
/// grounds its columns (`Some` for `sum`, `distinct` and `difference`; `None`
/// for `pipeline`, which is read through no chart), and what it computes.
/// Carried in the page's sidecar as a request of the declared kind
/// `projection`; the language tier computes it wherever the rows are resolved,
/// and no host is asked for it.
type PageProjection =
    {
        /// The key of the request whose rows the projection reads.
        Source: string
        /// The id of the `Chart` that draws `Source`'s rows, or `None` for a
        /// `pipeline` projection, which is read through no chart.
        Node: string option
        Kind: ProjectionKind
    }

/// Companion values for [[BindingSources]]. Data-only: the identity defaults
/// and the empty record. Resolution lives in the renderer.
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module BindingSources =

    /// The default `II18nResolver`. Pass-through identity:
    /// returns the debug placeholder `[i18n:<key>]` for every key so missing
    /// translations stay visually loud in dev. Apps wire a real resolver
    /// (a platform host's i18n resolver, or a hand-rolled
    /// gettext / ICU / template-string resolver) by replacing
    /// `BindingSources.I18nResolver`.
    let passthroughI18nResolver: II18nResolver =
        { new II18nResolver with
            member _.Resolve(key, _args) = sprintf "[i18n:%s]" key }

    /// The empty `BindingSources` — useful for tests and for the renderer
    /// scaffolding before consumer data plumbing lands.
    let empty: BindingSources =
        { QueryResults = Map.empty
          State = Map.empty
          Filters = Map.empty
          Selections = Map.empty
          ComputedContext = BindingContext.empty
          I18n = Map.empty
          I18nResolver = passthroughI18nResolver
          Locale = ""
          CapabilityInvoker = (fun _ _ -> Deferred.Pending)
          Now = ""
          LiveTransforms = None
          ParameterDependents = Map.empty
          SourceAccounts = Map.empty }

    /// The disclosure account stored for `name` in `sources`
    /// (`SourceAccount.complete` when `name` has no entry in `SourceAccounts`).
    let accountOf (name: string) (sources: BindingSources) : SourceAccount =
        Map.tryFind name sources.SourceAccounts
        |> Option.defaultValue SourceAccount.complete

    /// Update `name`'s disclosure account in `sources`, omitting default
    /// entries so `SourceAccounts` stays `Map.empty` when every answer is
    /// complete and carries no marks or notes.
    let withAccount (name: string) (account: SourceAccount) (sources: BindingSources) : BindingSources =
        let next =
            if SourceAccount.isDefault account then
                if Map.containsKey name sources.SourceAccounts then
                    Map.remove name sources.SourceAccounts
                else
                    sources.SourceAccounts
            else
                Map.add name account sources.SourceAccounts

        if obj.ReferenceEquals(next, sources.SourceAccounts) then
            sources
        else
            { sources with SourceAccounts = next }

    /// The sources whose requests depend on any of `changes` (Phase 2523), in
    /// name order. A parameter nobody depends on contributes nothing.
    let dependentsOf (sources: BindingSources) (changes: ParameterChange list) : string list =
        changes
        |> List.collect (fun c ->
            match Map.tryFind c.Name sources.ParameterDependents with
            | Some names -> Set.toList names
            | None -> [])
        |> List.distinct
        |> List.sort

    let private judgeAnswer
        (check: string -> Schema -> string list)
        (name: string)
        (answer: Result<ResolvedSource, string>)
        : SourceOutcome =
        let refuse reason =
            Error { Source = name; Reason = reason }

        match answer with
        | Error reason -> refuse reason
        | Ok r ->
            match r.Schema |> Option.map (check name) |> Option.defaultValue [] with
            | [] -> Ok(name, r.Value, ResolvedSource.account r)
            | defects -> refuse (String.concat "; " defects)

    /// Ask the host's resolver again for exactly the sources that depend on
    /// `changes` (Phase 2523) and say what became of each.
    ///
    /// `check` is the typed check (`QueryBinding.check` over the tree the caller
    /// holds): it takes the source's name and its resolved schema and returns
    /// the defects as messages. It is a function because this file compiles
    /// before `QueryBinding` and holds no tree. A result with defects is refused
    /// rather than rendered, and a source with no schema is not checked. A
    /// resolver that throws refuses its source. Nothing beyond the dependents is
    /// asked, so a source no changed parameter names is never touched.
    let reResolve
        (resolve: SourceResolver)
        (check: string -> Schema -> string list)
        (sources: BindingSources)
        (changes: ParameterChange list)
        : SourceOutcome list =
        dependentsOf sources changes
        |> List.map (fun name ->
            let answer =
                try
                    resolve changes name
                with ex ->
                    Error ex.Message

            judgeAnswer check name answer)

    /// Ask the host's async resolver again for exactly the sources that depend
    /// on `changes` (Phase 2558) and say what became of each — the Fable-portable
    /// async twin of [[reResolve]]. Each dependent is asked, judged by `check`,
    /// and any thrown exception is turned into a named refusal. Nothing beyond
    /// the dependents is asked.
    let reResolveAsync
        (resolve: SourceResolverAsync)
        (check: string -> Schema -> string list)
        (sources: BindingSources)
        (changes: ParameterChange list)
        : Async<SourceOutcome list> =
        let resolveOne name =
            async {
                let! answer =
                    async {
                        try
                            return! resolve changes name
                        with ex ->
                            return Error ex.Message
                    }

                return judgeAnswer check name answer
            }

        match dependentsOf sources changes with
        | [] -> async { return [] }
        | [ single ] ->
            async {
                let! outcome = resolveOne single
                return [ outcome ]
            }
        | targets ->
            async {
                let! outcomes = targets |> List.map resolveOne |> Async.Parallel
                return Array.toList outcomes
            }

    /// The initial newest-wins state: no askings recorded yet (Phase 2558).
    let emptyReResolutionState: ReResolutionState =
        { LastSequence = 0
          NewestBySource = Map.empty }

    /// The source name an outcome answers (Phase 2558).
    let outcomeSource (outcome: SourceOutcome) : string =
        match outcome with
        | Ok(name, _, _) -> name
        | Error refusal -> refusal.Source

    /// Begin a new asking for `changes` over `targets` (Phase 2558): advances
    /// the monotonic sequence number by one, stamps `changes` with it, and
    /// records it as the newest asking for every source in `targets`.
    let beginAsking
        (targets: string list)
        (changes: ParameterChange list)
        (state: ReResolutionState)
        : SequencedParameterChange * ReResolutionState =
        let sequence = state.LastSequence + 1

        let newest =
            targets
            |> List.fold (fun acc key -> Map.add key sequence acc) state.NewestBySource

        { Sequence = sequence
          Changes = changes },
        { LastSequence = sequence
          NewestBySource = newest }

    /// The newest-wins rule (Phase 2558): keep only the outcomes whose asking
    /// `sequence` is still the newest recorded for that outcome's source in
    /// `state`. Stale answers are discarded and never drawn.
    let admitOutcomes (state: ReResolutionState) (sequence: int) (outcomes: SourceOutcome list) : SourceOutcome list =
        outcomes
        |> List.filter (fun outcome -> Map.tryFind (outcomeSource outcome) state.NewestBySource = Some sequence)

    /// Fold `outcomes` into `sources` (Phase 2523, D113): a fresh answer
    /// replaces both the source's result and its disclosure account atomically;
    /// a complete answer carrying no marks or notes, or a [[SourceRefusal]],
    /// removes any prior `SourceAccounts` entry so no mark, note or incomplete
    /// flag ever outlives the answer it came with.
    let applyOutcomes (sources: BindingSources) (outcomes: SourceOutcome list) : BindingSources =
        let results, accounts =
            outcomes
            |> List.fold
                (fun (resAcc, accMap) o ->
                    match o with
                    | Ok(name, value, account) ->
                        let nextAcc =
                            if SourceAccount.isDefault account then
                                if Map.containsKey name accMap then
                                    Map.remove name accMap
                                else
                                    accMap
                            else
                                Map.add name account accMap

                        Map.add name value resAcc, nextAcc
                    | Error refusal ->
                        let nextAcc =
                            if Map.containsKey refusal.Source accMap then
                                Map.remove refusal.Source accMap
                            else
                                accMap

                        Map.add refusal.Source (Unchecked.nonNull (box refusal)) resAcc, nextAcc)
                (sources.QueryResults, sources.SourceAccounts)

        { sources with
            QueryResults = results
            SourceAccounts = accounts }

    /// Fold `outcomes` into `sources` under the newest-wins rule (Phase 2558):
    /// only outcomes whose `sequence` is still the newest for their source in
    /// `state` are applied; stale answers leave `sources` untouched.
    let applySequencedOutcomes
        (state: ReResolutionState)
        (sequence: int)
        (sources: BindingSources)
        (outcomes: SourceOutcome list)
        : BindingSources =
        admitOutcomes state sequence outcomes |> applyOutcomes sources
