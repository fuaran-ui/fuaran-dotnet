module Fuaran.UI.Ops.Apply

// ============================================================================
//  Fuaran tree-op apply engine — main entry point.
//
//  apply : TreeOp<'Msg> -> Node<'Msg> -> Result<Node<'Msg>, ApplyError>
//
//  Sequential within a turn (§4g lines 951–957): callers fold across an op
//  list themselves, or wrap the list in `TreeOp.Batch` to get all-or-nothing
//  atomicity. The engine never partially mutates a tree — on any error path,
//  the input tree is returned unchanged via the Result.Error branch (the
//  caller's reference is unchanged, so "revert" is implicit).
//
//  Per-op dispatch tables live below. Adding a new NodeKind requires
//  updating:
//   - `Introspect.kindName`            (always)
//   - `Introspect.availableFields`     (always)
//   - `Introspect.availableBindingSlots` (when the new kind has Binding-typed slots)
//   - `Introspect.getChildren` + `withChildren` (when the new kind is a layout)
//   - `updateField*` dispatch          (when the kind should support UpdateProp)
//   - `updateNested*` dispatch + `Introspect.availableNestedPaths`
//                                      (when the kind has a list-of-record /
//                                       list-of-scalar field that should take
//                                       nested UpdateProp paths — Phase 364;
//                                       the two tables must stay in sync)
//   - `replaceBinding*` dispatch       (when the kind has Binding-typed slots)
//   - `AiTools.Tools.extractBindings` + `extractSlot` (the introspection mirror
//      of `availableBindingSlots`; lives in the Fuaran.UI.AiTools package, but
//      must carry an arm for every Binding-typed slot the two tables above do)
//  The three Binding-slot tables (`availableBindingSlots`, `replaceBinding*`,
//  `extractSlot`) are asserted mutually consistent by the Phase 118 property
//  test in Fuaran.UI.AiTools.Tests — a slot added to one but not the others
//  fails the build.
//  Missing any of these turns the new kind into "AI gets a structured
//  PathNotSupportedYet hint enumerating what *is* supported" — which is the
//  graceful failure mode by design, not a defect.
// ============================================================================

#nowarn "3261"

open System.Collections.Generic
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.Ops.Introspect

// ─── Error builders ────────────────────────────────────────────────────────

let private nodeNotFound (NodeId rawId) : ApplyError =
    { Code = ApplyErrorCode.NodeNotFound
      Message = sprintf "Node '%s' not found in tree." rawId
      Hint = ApplyHint.empty }

let private parentNotFound (NodeId rawId) : ApplyError =
    { Code = ApplyErrorCode.ParentNotFound
      Message = sprintf "Parent node '%s' not found in tree." rawId
      Hint = ApplyHint.empty }

let private childlessKind (kind: NodeKind<'Msg>) (NodeId rawId) : ApplyError =
    { Code = ApplyErrorCode.ChildlessKind
      Message =
        sprintf
            "Node '%s' (kind=%s) has no Children field — only Layout kinds accept structural child ops."
            rawId
            (kindName kind)
      Hint =
        { ApplyHint.empty with
            NodeKind = Some(kindName kind)
            Suggestion =
                Some
                    "Address a Layout node (Box / SplitPanel / Tabs / Stepper / SummaryList / Disclosure / Modal / ScrollArea)." } }

let private duplicateNodeId (NodeId rawId) : ApplyError =
    { Code = ApplyErrorCode.DuplicateNodeId
      Message = sprintf "NodeId '%s' is already present in the tree; ids must be unique per §4g." rawId
      Hint =
        { ApplyHint.empty with
            Suggestion = Some "Pick a different id, or RemoveNode the existing occurrence first." } }

let private fieldNotFound (kind: NodeKind<'Msg>) (NodeId rawId) (field: string) (otherNodes: NodeId list) : ApplyError =
    let suggestion =
        match otherNodes with
        | [] -> None
        | (NodeId otherId) :: _ ->
            Some(
                sprintf
                    "Field '%s' exists on node '%s' (and others) — UpdateProp against that node instead."
                    field
                    otherId
            )

    { Code = ApplyErrorCode.FieldNotFound
      Message = sprintf "Field '%s' not found on node '%s' (kind=%s)." field rawId (kindName kind)
      Hint =
        { ApplyHint.empty with
            NodeKind = Some(kindName kind)
            AvailableFields = availableFields kind
            NodesWithField =
                if List.isEmpty otherNodes then
                    None
                else
                    Some(field, otherNodes)
            Suggestion = suggestion } }

let private slotNotFound (kind: NodeKind<'Msg>) (NodeId rawId) (slot: string) : ApplyError =
    { Code = ApplyErrorCode.SlotNotFound
      Message = sprintf "Binding slot '%s' not found on node '%s' (kind=%s)." slot rawId (kindName kind)
      Hint =
        { ApplyHint.empty with
            NodeKind = Some(kindName kind)
            AvailableFields = availableBindingSlots kind } }

let private kindMismatch (message: string) (hint: ApplyHint) : ApplyError =
    { Code = ApplyErrorCode.KindMismatch
      Message = message
      Hint = hint }

let private pathGrammarSuggestion =
    "Paths are dot-separated field segments with optional 0-based list indices, e.g. Columns[0].Label."

/// PathInvalid — the path violates the WIRE_FORMAT.md §3.4 grammar. When the
/// target node resolved, the hint enumerates its addressable paths (top-level
/// fields + nested patterns) so the AI recovers in one turn.
let private pathInvalidWith (path: string) (reason: string) (resolved: NodeKind<'Msg> option) : ApplyError =
    let hint =
        match resolved with
        | Some kind ->
            { ApplyHint.empty with
                NodeKind = Some(kindName kind)
                AvailableFields = availableFields kind @ availableNestedPaths kind
                Suggestion = Some pathGrammarSuggestion }
        | None ->
            { ApplyHint.empty with
                Suggestion = Some pathGrammarSuggestion }

    { Code = ApplyErrorCode.PathInvalid
      Message = sprintf "Path '%s' is structurally invalid: %s." path reason
      Hint = hint }

/// PathInvalid — a list-typed segment was addressed without an index
/// (`Columns.Label`). Names the indexed form + the element count.
let private missingListIndex (kind: NodeKind<'Msg>) (NodeId rawId) (listField: string) (count: int) : ApplyError =
    { Code = ApplyErrorCode.PathInvalid
      Message =
        sprintf
            "Field '%s' on node '%s' (kind=%s) is a list — address an element with a 0-based index (the list has %d element(s))."
            listField
            rawId
            (kindName kind)
            count
      Hint =
        { ApplyHint.empty with
            NodeKind = Some(kindName kind)
            AvailableFields = availableNestedPaths kind
            Suggestion = Some(sprintf "Index the list: %s[i] with 0 <= i < %d." listField count) } }

/// PositionOutOfRange — a nested path's list index is outside the list.
let private nestedIndexOutOfRange
    (kind: NodeKind<'Msg>)
    (NodeId rawId)
    (listField: string)
    (count: int)
    (requested: int)
    : ApplyError =
    { Code = ApplyErrorCode.PositionOutOfRange
      Message =
        sprintf
            "Index %d is out of range for '%s' on node '%s' (%s)."
            requested
            listField
            rawId
            (if count = 0 then
                 "the list is empty"
             else
                 sprintf "valid: 0..%d" (count - 1))
      Hint =
        { ApplyHint.empty with
            NodeKind = Some(kindName kind)
            AvailableFields = availableNestedPaths kind
            Suggestion =
                Some(
                    if count = 0 then
                        sprintf "'%s' has no elements — install content via EditNode first." listField
                    else
                        sprintf "Pick an index between 0 and %d." (count - 1)
                ) } }

/// FieldNotFound at a nested segment — the hint enumerates the sub-paths
/// available at the failing segment (the §4d enumerate-alternatives
/// discipline, one level down).
let private nestedFieldNotFound
    (kind: NodeKind<'Msg>)
    (NodeId rawId)
    (path: string)
    (failingSegment: string)
    (availableAtSegment: string list)
    : ApplyError =
    { Code = ApplyErrorCode.FieldNotFound
      Message =
        sprintf "Field '%s' (in path '%s') not found on node '%s' (kind=%s)." failingSegment path rawId (kindName kind)
      Hint =
        { ApplyHint.empty with
            NodeKind = Some(kindName kind)
            AvailableFields = availableAtSegment
            Suggestion = Some(sprintf "Available at this segment: %s." (String.concat ", " availableAtSegment)) } }

let private pathNotSupportedYet (kind: NodeKind<'Msg>) (NodeId rawId) (path: string) : ApplyError =
    { Code = ApplyErrorCode.PathNotSupportedYet
      Message =
        sprintf "Path '%s' on node '%s' (kind=%s) is not yet supported by the apply engine." path rawId (kindName kind)
      Hint =
        { ApplyHint.empty with
            NodeKind = Some(kindName kind)
            AvailableFields = availableFields kind @ availableNestedPaths kind
            Suggestion = Some "Use a structural op (EditNode / InsertChild / RemoveNode) instead." } }

let private orderingMismatch (NodeId rawId) (expected: NodeId list) : ApplyError =
    let expectedRaw =
        expected |> List.map (fun (NodeId s) -> sprintf "'%s'" s) |> String.concat ", "

    { Code = ApplyErrorCode.OrderingMismatch
      Message =
        sprintf
            "ReorderChildren for '%s' did not list exactly the current child ids — expected: [%s]."
            rawId
            expectedRaw
      Hint =
        { ApplyHint.empty with
            AvailableFields = expected |> List.map (fun (NodeId s) -> s)
            Suggestion = Some "Provide a permutation of the parent's current child ids." } }

// ─── Binding-cast helper ───────────────────────────────────────────────────

/// Reshape a `Binding<obj>` (the wire-shape `ReplaceBinding` carries) into a
/// typed `Binding<'T>` by composing each case's payload through `unbox<'T>`.
/// Predicate gating the boxed-value cast-mismatch handlers below. The apply
/// engine only ever wants to recover from an `InvalidCastException` thrown by
/// `unbox` / `castBinding` on an inner-type mismatch; any other exception must
/// propagate. Fable cannot type-test exceptions (`with :? InvalidCastException`
/// is a compile error), so the handlers use `with ex when isCastMismatch ex`
/// instead: under .NET this narrows to `InvalidCastException` exactly as before;
/// under the Fable browser host it accepts any exception (equivalent in
/// practice — Fable's `unbox` is a no-op that throws nothing, so the guarded
/// recovery never fires there). (Phase 191 — Fable-portable apply engine.)
let inline private isCastMismatch (ex: exn) : bool =
#if FABLE_COMPILER
    true
#else
    (ex :? System.InvalidCastException)
#endif

/// Throws on Static / State whose inner value is not actually the right
/// runtime type; the apply engine catches and surfaces as KindMismatch.
/// `mapBinding` is the converter-parametric walker; `castBinding` composes it
/// with `unbox<'T>` (the historical shape), and the rows slot composes it with
/// the structural `castRowSeq` (fuaran#665 — an element-wise reshape `unbox`
/// alone cannot express).
///
/// Phase 2926 — a default is read by `readDefault`, the slot's own decode rule (§3.4): a
/// default it cannot read is no default here, and `applyOne` carries it as written (§5).
let rec private mapBinding<'T> (conv: obj -> 'T) (readDefault: obj -> 'T option) (b: Binding<obj>) : Binding<'T> =
    match b with
    | Binding.Static v -> Binding.Static(v |> Option.map conv)
    | Binding.Query(name, accessor, dependsOn) -> Binding.Query(name, accessor >> conv, dependsOn)
    | Binding.Filter(name, dv) -> Binding.Filter(name, dv |> Option.bind readDefault)
    | Binding.Selection(id, accessor, dv, fld) ->
        Binding.Selection(id, accessor >> conv, dv |> Option.bind readDefault, fld)
    | Binding.State(key, defaultValue) -> Binding.State(key, defaultValue |> Option.bind readDefault)
    | Binding.Computed f -> Binding.Computed(f >> conv)
    // Phase 765 — the host furnishes the instant; the accessor composes like
    // any other obj-erased source.
    | Binding.Now(accessor, grain) -> Binding.Now(accessor >> conv, grain)
    // i18n bindings carry only string key + JVal-typed args, no
    // 'T payload to cast. Pass through; the resolver enforces 'T = string at
    // resolution time.
    | Binding.I18n(key, args) -> Binding.I18n(key, args)
    // Local bindings carry an initialFrom of the same 'T plus
    // obj-erased onCommit / format / parse. Recurse initialFrom; box-wrap
    // 'T → obj on the obj-typed projections so the typed payload matches.
    // Fuaran-UI Phase 1538 — `codec` and `commitTo` are WIRE data, not closures,
    // so they carry across the erasure untouched: a cast that dropped them would
    // silently turn a declared buffer back into an inert one.
    | Binding.Local(flushOn, format, initialFrom, onCommit, parse, codec, commitTo) ->
        Binding.Local(
            flushOn,
            (fun (t: 'T) -> format (box t)),
            mapBinding conv readDefault initialFrom,
            onCommit |> Option.map (fun oc -> fun (t: 'T) -> oc (box t)),
            (fun s -> parse s |> Result.map conv),
            codec,
            commitTo
        )
    // Format bindings carry a `Binding<float>` source + bounded
    // Format / LocaleSource — no 'T payload to cast (the formatter always
    // produces a string). Pass through; the resolver enforces 'T = string
    // at resolution time (same posture as `Binding.I18n`).
    | Binding.Format(source, format, locale) -> Binding.Format(source, format, locale)
    // Transform bindings carry a `Fuaran.Core` source + pipeline (no 'T payload — the rows are
    // produced obj-boxed by the evaluator). Pass through; the resolver evaluates it at resolution
    // time (same posture as `Binding.Format` / `Binding.I18n`).
    // `parameters` are `Binding<obj>` sources (no outer 'T payload — like I18n args), so they pass
    // through unchanged alongside the source + pipeline.
    | Binding.Transform(source, pipeline, parameters) -> Binding.Transform(source, pipeline, parameters)
    // Fuaran-UI Phase 1534 — the expression yields a CELL, boxed by the evaluator,
    // so there is no 'T payload to cast here either. Pass through; the resolver
    // evaluates it at resolution time (the `Binding.Transform` posture above).
    | Binding.Expr(expr, parameters) -> Binding.Expr(expr, parameters)
    // Invoke bindings carry a capability id + scalar args (no 'T payload — the resolved value is a
    // host-produced `Deferred`). Pass through; the resolver dispatches at resolution time.
    | Binding.Invoke(capabilityId, args) -> Binding.Invoke(capabilityId, args)

/// A default the cast takes as it is (an in-process value of the slot's type), else the one the
/// slot's decode rule `read` reads from it.
let private castDefault (conv: obj -> 'T) (read: obj -> 'T option) (v: obj) : 'T option =
    try
        Some(conv v)
    with ex when isCastMismatch ex ->
        read v

let private castBinding<'T> (read: obj -> 'T option) (b: Binding<obj>) : Binding<'T> =
    mapBinding unbox<'T> (castDefault unbox<'T> read) b

/// fuaran#665 — reshape a boxed rows payload into the typed `Row seq`. A
/// decoded `ReplaceBinding` payload carries rows as an `obj` list whose
/// elements are boxed `Map<string,obj>` (`decodeObj`'s object shape), so the
/// element-wise unbox is exact; a host-built payload already carrying a
/// `Row seq` passes through the same route via `seq` covariance. EAGER by
/// design: a mismatched element must throw here, inside the guarded `try`,
/// not lazily at first enumeration during render.
let private castRowSeq (v: obj) : Row seq =
    unbox<obj seq> v |> Seq.toList |> List.map unbox<Row> |> Seq.ofList

let private castRows (b: Binding<obj>) : Binding<Row seq> =
    mapBinding castRowSeq (castDefault castRowSeq JsonDecode.Coerce.defaultRows) b

// ─── UpdateProp dispatch — per spec-record top-level fields ────────────────
//
// Each dispatch returns `Result<NodeKind<'Msg>, string>` — `Error msg` is
// caught above and folded into `fieldNotFound` / `kindMismatch` /
// `pathNotSupportedYet` as appropriate. The `PropValue` payload is lowered to
// a single `obj` representation at the `applyOne` entry (see
// `PropValue.toObj`): a `Native` carries a boxed F# value of the field's
// expected type (the in-process fast path); a `Wire` lowers its `JVal` to the
// structural shapes the `JsonDecode.Coerce.*` decoders parse.

type private UpdateResult<'Msg> =
    | Updated of NodeKind<'Msg>
    | UnknownField
    | NotSupportedYet
    | TypeMismatch of string
    /// The value is one the field's slot can hold but a WIRE_FORMAT 21 bound
    /// refuses - the decoder's `LIMIT_EXCEEDED`, met on the write path
    /// (Phase 1925). Kept apart from `TypeMismatch` so the refusal carries the
    /// shared `LimitExceeded` code the decode-side twin does.
    | OverLimit of string

/// Coerce the boxed `obj` carried by an `UpdateProp` value into the
/// dispatcher's expected typed `'T`. Native F# callers (typed orchestrator
/// paths, `Action.CommitLocal` test fixtures, etc.) hand us a `box typedValue`
/// which `unbox<'T>` resolves directly — the .NET fast path. The wire-decoder
/// path (`Fuaran.UI.Ops.JsonDecode.decodeOp` → `UpdateProp`) emits primitives /
/// `Map<string, obj>` shapes for DU / record / option values that direct unbox
/// can't resolve (it throws `InvalidCastException`); the fallback runs the
/// structural `JsonDecode.Coerce.*` decoder named explicitly at the call site.
/// The `KindMismatch` surfaced by the apply engine when both paths fail carries
/// the structural decoder's error message so the AI consumer gets a
/// discriminator-shape-aware hint rather than a CLR cast string.
///
/// **Why the coercer is named statically (not dispatched on `typeof<'T>`):**
/// under Fable, `unbox` is a runtime no-op that never throws, so the
/// `InvalidCastException`-guarded fallback below would be *dead code* and a
/// wire value would pass through structurally un-coerced — silently mis-shaping
/// every `TextSource` / `Binding<_>` / format field. And Fable erases generic
/// type arguments, so the old `typeof<'T>` dispatch couldn't recover the right
/// decoder there either. Naming the coercer at the call site makes coercion run
/// identically on both pipelines: Fable runs it unconditionally; .NET keeps the
/// fast-path-then-fallback shape. (Phase 191 — Fable-portable apply engine.)
///
/// The coercer refuses with its typed `DecodeError` (Phase 2065); the apply
/// engine keeps only its `Message`, because the `KindMismatch` it re-frames into
/// is an `ApplyError` whose §4d envelope has no slot for a decode code.
let inline private coerceField (coerce: obj -> Result<'T, JsonDecode.DecodeError>) (v: obj) : Result<'T, string> =
#if FABLE_COMPILER
    coerce v |> Result.mapError (fun e -> e.Message)
#else
    try
        Ok(unbox<'T> v)
    with ex when isCastMismatch ex ->
        coerce v |> Result.mapError (fun e -> e.Message)
#endif

// A `PropValue` lowers to the coercer-facing `obj` at the `applyOne` entry via
// the shared `PropValue.toObj` (Ops.Abstractions): `Native` passes through
// untouched; `Wire` lowers to the structural shapes the `JsonDecode.Coerce.*`
// decoders parse (numbers boxed as `float`, objects as `Map<string, obj>`) —
// byte-for-byte the representation the wire decoder's old obj path produced,
// so the whole per-field dispatch below is agnostic to which population
// arrived.

let private updateMetric (field: string) (v: obj) (spec: MetricSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Metric(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Value" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBindingFloat v
            |> Result.map (fun x -> { spec with Value = x }))
    | "Format" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryCellFormat v
            |> Result.map (fun x -> { spec with Format = x }))
    | "Tone" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTone v
            |> Result.map (fun x -> { spec with Tone = x }))
    | "Weight" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStyleWeight v
            |> Result.map (fun x -> { spec with Weight = x }))
    | "Emphasis" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryEmphasis v
            |> Result.map (fun x -> { spec with Emphasis = x }))
    | "Trend" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBindingFloatOption v
            |> Result.map (fun x -> { spec with Trend = x }))
    | "TrendFormat" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryCellFormatOption v
            |> Result.map (fun x -> { spec with TrendFormat = x }))
    | "TrendPolarity" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTrendPolarity v
            |> Result.map (fun x -> { spec with TrendPolarity = x }))
    | "Icon" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Icon = x }))
    | "Subtext" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Subtext = x }))
    | _ -> UnknownField

let private updateHeading (field: string) (v: obj) (spec: HeadingSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Heading(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Level" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryInt v
            |> Result.map (fun x -> { spec with Level = x }))
    | "Text" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Text = x }))
    | "Variant" ->
        // Additive HeadingVariant DU axis.
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryHeadingVariant v
            |> Result.map (fun x -> { spec with Variant = x }))
    | _ -> UnknownField

let private updateMarkdown (field: string) (v: obj) (spec: MarkdownSpec) : UpdateResult<'Msg> =
    match field with
    | "Text" ->
        match coerceField JsonDecode.Coerce.tryTextSource v with
        | Ok x -> Updated(NodeKind.Markdown({ spec with Text = x }))
        | Error msg -> TypeMismatch msg
    | _ -> UnknownField

let private updateText (field: string) (v: obj) (spec: TextSpec) : UpdateResult<'Msg> =
    match field with
    | "Text" ->
        match coerceField JsonDecode.Coerce.tryTextSource v with
        | Ok x -> Updated(NodeKind.Text({ spec with Text = x }))
        | Error msg -> TypeMismatch msg
    | _ -> UnknownField

let private updateBadge (field: string) (v: obj) (spec: BadgeSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Badge(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Variant" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBadgeVariant v
            |> Result.map (fun x -> { spec with Variant = x }))
    | _ -> UnknownField

let private updateLink (field: string) (v: obj) (spec: LinkSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Link(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Href" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBindingString v
            |> Result.map (fun x -> { spec with Href = x }))
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Rel" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Rel = x }))
    | "Target" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Target = x }))
    | "Download" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Download = x }))
    | _ -> UnknownField

// `Rows` takes the decoder's two rules in the decoder's order (Phase 1925):
// 7.1 decides whether the value is an integer at all (`TypeMismatch`), then
// the 21.9 bound refuses a count the renderer would loop over (`OverLimit`).
// The bound runs on the COERCED int, so a `Native` payload the .NET fast path
// unboxed is held to it as surely as a wire value.
let private updateSkeleton (field: string) (v: obj) (spec: SkeletonSpec) : UpdateResult<'Msg> =
    match field with
    | "Rows" ->
        match coerceField JsonDecode.Coerce.tryInt v with
        | Error msg -> TypeMismatch msg
        | Ok rows ->
            match JsonDecode.Coerce.boundSkeletonRows rows with
            | Ok x -> Updated(NodeKind.Skeleton({ spec with Rows = x }))
            | Error e -> OverLimit e.Message
    | _ -> UnknownField

// Phase 821 — the standalone Icon display kind's field surface.
let private updateIcon (field: string) (v: obj) (spec: IconSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Icon(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Icon" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryString v
            |> Result.map (fun x -> { spec with Icon = x }))
    | "Size" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryIconSize v
            |> Result.map (fun x -> { spec with Size = x }))
    | "Tone" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTone v
            |> Result.map (fun x -> { spec with Tone = x }))
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Label = x }))
    | _ -> UnknownField

let private updateCallout (field: string) (v: obj) (spec: CalloutSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Callout(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Tone" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTone v
            |> Result.map (fun x -> { spec with Tone = x }))
    | "Heading" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Heading = x }))
    | "Body" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Body = x }))
    | "Icon" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Icon = x }))
    | "Dismissable" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Dismissable = x }))
    | _ -> UnknownField

let private updateProgress (field: string) (v: obj) (spec: ProgressSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Progress(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Fraction" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBindingFloat v
            |> Result.map (fun x -> { spec with Fraction = x }))
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Caveat" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Caveat = x }))
    | "Indeterminate" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Indeterminate = x }))
    | "Tone" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTone v
            |> Result.map (fun x -> { spec with Tone = x }))
    | _ -> UnknownField

// Phase 390 — the unified container's field-level UpdateProp. Accepts the
// retired kinds' field names (`Orientation` / `Wrap` on a Flex box, `Cols` /
// `TemplateColumns` on a Grid box, `Heading` on any) so pre-merge op-streams
// replaying `UpdateProp` against an upgraded `Box` node keep working. A field
// that does not match the box's current layout mode is `UnknownField`.
let private updateBox (field: string) (v: obj) (spec: BoxSpec<'Msg>) : UpdateResult<'Msg> =
    let updated (s: BoxSpec<'Msg>) = Updated(NodeKind.Box(s))

    match field, spec.Layout with
    | "Orientation", BoxLayout.Flex(_, wrap, gap) ->
        match coerceField JsonDecode.Coerce.tryOrientation v with
        | Ok x ->
            updated
                { spec with
                    Layout = BoxLayout.Flex(x, wrap, gap) }
        | Error msg -> TypeMismatch msg
    | "Wrap", BoxLayout.Flex(direction, _, gap) ->
        match coerceField JsonDecode.Coerce.tryBool v with
        | Ok x ->
            updated
                { spec with
                    Layout = BoxLayout.Flex(direction, x, gap) }
        | Error msg -> TypeMismatch msg
    | "Cols", BoxLayout.Grid(_, templateColumns, gap) ->
        match coerceField JsonDecode.Coerce.tryInt v with
        | Ok x ->
            updated
                { spec with
                    Layout = BoxLayout.Grid(x, templateColumns, gap) }
        | Error msg -> TypeMismatch msg
    // `Masonry` carries the same column count and so takes the same field name.
    // Without this arm `availableFields` would advertise `Cols` on a masonry box
    // and `UpdateProp` would answer `UnknownField` — an introspection surface
    // that names a field it cannot set.
    | "Cols", BoxLayout.Masonry(_, gap) ->
        match coerceField JsonDecode.Coerce.tryInt v with
        | Ok x ->
            updated
                { spec with
                    Layout = BoxLayout.Masonry(x, gap) }
        | Error msg -> TypeMismatch msg
    | "TemplateColumns", BoxLayout.Grid(cols, _, gap) ->
        // Additive optional `string option` field. Accepts either a raw string
        // (sugar — wraps in `Some`) or an explicit `string option` payload.
        match coerceField JsonDecode.Coerce.tryStringOption v with
        | Ok x ->
            updated
                { spec with
                    Layout = BoxLayout.Grid(cols, x, gap) }
        | Error _ ->
            match coerceField JsonDecode.Coerce.tryString v with
            | Ok x ->
                updated
                    { spec with
                        Layout = BoxLayout.Grid(cols, Some x, gap) }
            | Error msg -> TypeMismatch msg
    | "Heading", _ ->
        match coerceField JsonDecode.Coerce.tryTextSourceOption v with
        | Ok x -> updated { spec with Heading = x }
        | Error msg -> TypeMismatch msg
    // Phase 1473 — the print-break declarations take `Wrap`'s disposition, not
    // `Children`'s: they are plain wire booleans with a coercion, so an
    // `UpdateProp` turns a keep-together on and off exactly as it turns flex
    // wrapping on and off. Matched on `_` for the layout, because they are
    // properties of the container and not of how it arranges its children.
    | "KeepTogether", _ ->
        match coerceField JsonDecode.Coerce.tryBool v with
        | Ok x -> updated { spec with KeepTogether = x }
        | Error msg -> TypeMismatch msg
    | "BreakBefore", _ ->
        match coerceField JsonDecode.Coerce.tryBool v with
        | Ok x -> updated { spec with BreakBefore = x }
        | Error msg -> TypeMismatch msg
    | "Children", _ -> NotSupportedYet
    | _ -> UnknownField

let private updateSplitPanel (field: string) (v: obj) (spec: SplitPanelSpec<'Msg>) : UpdateResult<'Msg> =
    match field with
    | "Weight" ->
        match coerceField JsonDecode.Coerce.tryFloat v with
        | Ok x -> Updated(NodeKind.SplitPanel({ spec with Weight = x }))
        | Error msg -> TypeMismatch msg
    | "Children" -> NotSupportedYet
    | _ -> UnknownField

let private updateTabs (field: string) (v: obj) (spec: TabsSpec<'Msg>) : UpdateResult<'Msg> =
    match field with
    | "Orientation" ->
        match coerceField JsonDecode.Coerce.tryOrientation v with
        | Ok x -> Updated(NodeKind.Tabs({ spec with Orientation = x }))
        | Error msg -> TypeMismatch msg
    | "Children" -> NotSupportedYet
    | _ -> UnknownField

let private updateStepper (field: string) (v: obj) (spec: StepperSpec<'Msg>) : UpdateResult<'Msg> =
    match field with
    | "ActiveStep" ->
        match coerceField JsonDecode.Coerce.tryBindingInt v with
        | Ok x -> Updated(NodeKind.Stepper({ spec with ActiveStep = x }))
        | Error msg -> TypeMismatch msg
    | "Children" -> NotSupportedYet
    | _ -> UnknownField

let private updateSummaryList (field: string) (v: obj) (spec: SummaryListSpec<'Msg>) : UpdateResult<'Msg> =
    // SummaryList carries an optional section heading + a Children
    // list. Children is structural and routes through the v1 "use a
    // structural op" hint, same as every other layout.
    match field with
    | "Heading" ->
        match coerceField JsonDecode.Coerce.tryTextSourceOption v with
        | Ok x -> Updated(NodeKind.SummaryList({ spec with Heading = x }))
        | Error msg -> TypeMismatch msg
    | "Children" -> NotSupportedYet
    | _ -> UnknownField

let private updateDisclosure (field: string) (v: obj) (spec: DisclosureSpec<'Msg>) : UpdateResult<'Msg> =
    // Disclosure carries Heading (required) + Open binding +
    // DefaultOpen bool + Children list. OnToggle is a closure — the apply
    // engine doesn't expose it as a field (mirrors Tabs.OnSelect).
    match field with
    | "Heading" ->
        match coerceField JsonDecode.Coerce.tryTextSource v with
        | Ok x -> Updated(NodeKind.Disclosure({ spec with Heading = x }))
        | Error msg -> TypeMismatch msg
    | "Open" ->
        match coerceField JsonDecode.Coerce.tryBindingBool v with
        | Ok x -> Updated(NodeKind.Disclosure({ spec with Open = x }))
        | Error msg -> TypeMismatch msg
    | "DefaultOpen" ->
        match coerceField JsonDecode.Coerce.tryBool v with
        | Ok x -> Updated(NodeKind.Disclosure({ spec with DefaultOpen = x }))
        | Error msg -> TypeMismatch msg
    | "Children" -> NotSupportedYet
    | _ -> UnknownField

let private updateLabelValueRow (field: string) (v: obj) (spec: LabelValueRowSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.LabelValueRow(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Value" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBindingFloat v
            |> Result.map (fun x -> { spec with Value = x }))
    | "Format" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryCellFormat v
            |> Result.map (fun x -> { spec with Format = x }))
    | "Emphasis" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryEmphasisFlag v
            |> Result.map (fun x -> { spec with Emphasis = x }))
    | "Help" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Help = x }))
    | _ -> UnknownField

let private updateFact (field: string) (v: obj) (spec: FactSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Fact(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Value" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Value = x }))
    | "Tone" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTone v
            |> Result.map (fun x -> { spec with Tone = x }))
    | "Emphasis" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryEmphasisFlag v
            |> Result.map (fun x -> { spec with Emphasis = x }))
    | "Help" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Help = x }))
    | "Icon" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Icon = x }))
    | "Reference" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Reference = x }))
    | _ -> UnknownField

let private updateFragmentDecl (field: string) (v: obj) (spec: FragmentDeclSpec<'Msg>) : UpdateResult<'Msg> =
    // The only structurally swappable field is
    // `Name` — rebrands the decl so refs targeting the new name resolve
    // here. The body is a Node subtree the AI swaps via EditNode against
    // the body's root NodeId (reachable through the tree walkers per
    // `Introspect.getChildren`'s FragmentDecl arm).
    match field with
    | "Name" ->
        match coerceField JsonDecode.Coerce.tryString v with
        | Ok name -> Updated(NodeKind.FragmentDecl { spec with Name = name })
        | Error msg -> TypeMismatch msg
    | _ -> UnknownField

let private updateFragmentRef (field: string) (v: obj) (spec: FragmentRefSpec<'Msg>) : UpdateResult<'Msg> =
    // Swap the referenced fragment by name. This is the
    // "swap a fragment reference" case —
    // a single op rebinds the ref to a different decl without
    // touching either body.
    match field with
    | "Name" ->
        match coerceField JsonDecode.Coerce.tryString v with
        | Ok name -> Updated(NodeKind.FragmentRef { spec with Name = name })
        | Error msg -> TypeMismatch msg
    | _ -> UnknownField

// ─── Input-family field updates ────────────────────────────────────────────
//
// The whole `NodeKind.Input` family previously returned `NotSupportedYet` for
// every top-level path, so no input control was editable field-by-field: the
// only way to change a button's text was to swap the entire node via
// `EditNode`. "Change this button's label" is about as ordinary as UI edits
// get, and `Introspect.availableFields` was already ADVERTISING `Label` for a
// Button — so the hint pointed authors at a path that then failed, which is a
// hint that manufactures the retry it exists to prevent.
//
// The division of labour these arms follow is the one the rest of the engine
// already uses, and it is why the handler and binding fields stay unsupported
// rather than being wired here:
//
//   * UpdateProp      — literal, field-shaped values (a label, a variant, a
//                       flag, an accept list).
//   * ReplaceBinding  — `Binding<_>` slots (`Select.Source` / `Select.Value`,
//                       and every kind's optional `Disabled`), which is what
//                       `Introspect.bindingSlots` enumerates them for.
//   * EditNode        — `Action<_>` handlers and closure-bearing fields
//                       (`OnClick`, `OnSubmit`, `OnChange`, `OnSelect`), which
//                       are not expressible as a wire value at all.
//
// A closure-bearing or binding field therefore reports `NotSupportedYet` (which
// names the right op in its remediation) rather than `UnknownField` (which
// would claim the field does not exist).

let private updateButton (field: string) (v: obj) (spec: ButtonSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Button(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Variant" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryButtonVariant v
            |> Result.map (fun x -> { spec with Variant = x }))
    | "Icon" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Icon = x }))
    | "Tooltip" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Tooltip = x }))
    | "OnClick"
    | "Disabled" -> NotSupportedYet
    | _ -> UnknownField

let private updateSelect (field: string) (v: obj) (spec: SelectSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Select(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Placeholder" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Placeholder = x }))
    | "Source"
    | "Value"
    | "OnChange"
    | "Disabled" -> NotSupportedYet
    | _ -> UnknownField

let private updateFileUpload (field: string) (v: obj) (spec: FileUploadSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.FileUpload(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Accept" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringList v
            |> Result.map (fun x -> { spec with Accept = x }))
    | "Multiple" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Multiple = x }))
    // Phase 1115 — the ingress gestures take `Multiple`'s disposition, not
    // `Disabled`'s: they are plain wire booleans with a coercion, so an
    // `UpdateProp` can turn a drop target on and off exactly as it can turn
    // multi-select on and off.
    | "DropTarget" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with DropTarget = x }))
    | "AcceptPaste" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with AcceptPaste = x }))
    // Phase 1116 — the capture device takes the optional-enum disposition
    // (`ModalSpec.Anchor`'s shape, not `Modality`'s): a `null` clears the
    // declaration back to the ordinary picker, a string names a device, and an
    // unreadable string is refused rather than read as "no device".
    | "Capture" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryCaptureSourceOption v
            |> Result.map (fun x -> { spec with Capture = x }))
    // Phase 1117 — the upload destination takes the optional-string
    // disposition: a `null` clears it back to the client-only control, a string
    // names a destination. The EMPTY STRING is refused here for the same reason
    // the decoder refuses it — it names an upload that can never stream — so an
    // `UpdateProp` cannot reach a state a decode could not.
    | "Destination" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.bind (fun x ->
                match x with
                | Some "" -> Error "expected a non-empty registered upload destination id"
                | _ -> Ok { spec with Destination = x }))
    // Phase 1548 — the two declared ceilings take the optional-integer
    // disposition: a `null` clears the declaration back to the unbounded
    // control, a positive number declares a ceiling. The positivity floor is
    // re-stated here for the reason the empty-destination refusal above is —
    // an `UpdateProp` must not reach a state a decode could not, or the tree
    // would be able to carry a control that can accept nothing by a route the
    // wire refuses.
    | "MaxBytes" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryIntOption v
            |> Result.bind (fun x ->
                match x with
                | Some n when n <= 0 -> Error "expected a positive integer ceiling"
                | _ -> Ok { spec with MaxBytes = x }))
    | "MaxFiles" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryIntOption v
            |> Result.bind (fun x ->
                match x with
                | Some n when n <= 0 -> Error "expected a positive integer ceiling"
                | _ -> Ok { spec with MaxFiles = x }))
    | "OnSelect"
    | "Disabled" -> NotSupportedYet
    | _ -> UnknownField

let private updateForm (field: string) (v: obj) (spec: FormSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Form(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "SubmitLabel" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with SubmitLabel = x }))
    // `Fields` is a collection: its items are addressed by the NESTED surface
    // (`Fields[i].Label` and friends, per Introspect.availableNestedPaths and
    // `updateNestedForm`), never replaced wholesale through a top-level path.
    | "Fields"
    | "OnSubmit"
    | "Disabled" -> NotSupportedYet
    | _ -> UnknownField

// ─── Display / Layout / Visualisation kinds added after the original table ──
//
// These were unwired for one reason, and it is worth naming because it is not
// a design constraint: each cited the previous omission as precedent. The chain
// begins with `Sparkline`, whose omission is CORRECT — its only field is a
// `Binding`, which is `ReplaceBinding`'s territory, so there is genuinely
// nothing for `UpdateProp` to do there. That valid special case was then quoted
// by kinds with two to five plainly settable fields each, across roughly 250
// phase numbers, and every individual instance looked reasonable beside the one
// before it. None of them was blocked by anything structural.
//
// The division of labour is unchanged: `Binding` slots stay `ReplaceBinding`'s,
// `Action` handlers and child subtrees stay `EditNode`'s and the structural
// ops', and both report `NotSupportedYet` so the refusal names the right op
// rather than denying the field exists.

let private updateImage (field: string) (v: obj) (spec: ImageSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Image(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Alt" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Alt = x }))
    | "Variant" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryImageVariant v
            |> Result.map (fun x -> { spec with Variant = x }))
    // Phase 1077 — the presentation slots are ordinary closed-enum fields, so
    // they join the field-level UpdateProp surface on the same terms as
    // `Variant`.
    | "Fit" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryImageFit v
            |> Result.map (fun x -> { spec with Fit = x }))
    | "AspectRatio" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryImageAspect v
            |> Result.map (fun x -> { spec with AspectRatio = x }))
    | "Loading" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryImageLoading v
            |> Result.map (fun x -> { spec with Loading = x }))
    // Phase 1078 — the caption is an optional TextSource, so it takes the
    // `CalloutSpec.Heading` shape: a `null` clears it, a value sets it.
    | "Caption" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Caption = x }))
    // Phase 1079 — an ordinary bool, so it takes the `CodeBlockSpec.Copyable`
    // shape exactly. Toggling the expansion affordance on a rendered image is
    // the kind of edit `UpdateProp` exists for.
    | "Expandable" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Expandable = x }))
    // `Src` is a Binding with no ReplaceBinding slot declared for Image, so it
    // is reachable only via EditNode today. Deliberately not advertised.
    | "Src" -> NotSupportedYet
    // Phase 1080 — `SrcSet` is a list of records each holding a `Binding`, so it
    // is reachable only via EditNode, exactly as `Src` is and for the same
    // reason: there is no field-level coercion from an untyped `obj` to a
    // binding-bearing structure, and inventing one for this slot alone would put
    // a bespoke parser on the update path. Named rather than left to fall
    // through to `UnknownField`, so the answer is "not yet" rather than "no such
    // field" — the distinction the two results exist to make.
    | "SrcSet" -> NotSupportedYet
    | _ -> UnknownField

/// Phase 1076 — the `Media` field surface. `Label`, `Controls` and `Loop` are
/// ordinary coercible scalars and take the shapes `ImageSpec.Alt` /
/// `CodeBlockSpec.Copyable` already established.
///
/// `Src` and `Kind` are both named rather than left to fall through, and for
/// the two DIFFERENT reasons the `NotSupportedYet` / `UnknownField` split
/// exists to record. `Src` is a `Binding` with no coercion from an untyped
/// `obj`, exactly as `ImageSpec.Src` is. `Kind` is a discriminated union
/// carrying its own payload, so setting it from a scalar would mean either
/// inventing a spelling for "Video with these two slots" or silently resetting
/// the video-only slots to their defaults on every switch — a whole-node
/// `EditNode` says what the author means without either.
/// Phase 1111 — the `Embed` field surface, and it is deliberately the SMALLEST
/// in this module. `Title` is an ordinary coercible `TextSource` and takes
/// `MediaSpec.Label`'s shape exactly.
///
/// The other three are all named rather than left to fall through, and each is
/// `NotSupportedYet` for its own reason. `Src` is a `Binding` with no coercion
/// from an untyped `obj`, the `ImageSpec.Src` disposition. `AspectRatio` is a
/// closed enum whose coercion exists but whose edit is presentational rather
/// than reactive, so it takes `Image.SrcSet`'s answer rather than a coercion
/// nobody asked for. `Permissions` is a LIST OF SECURITY RELAXATIONS: coercing
/// one out of an untyped `obj` is exactly the shape where a lenient parse widens
/// a sandbox, so the answer is a whole-node `EditNode` where the author states
/// the full set and the pre-emit validator sees it.
/// Phase 1120 — the `Tree` field surface, and every slot on it answers
/// `NotSupportedYet` rather than falling through to `UnknownField`.
///
/// `Items` is the recursive row structure: coercing a whole hierarchy out of an
/// untyped `obj` is the shape where a lenient parse silently drops a subtree, so
/// a rows edit is a whole-node `EditNode` where the author states the tree and
/// the pre-emit validator sees it — `Form.Fields`' disposition exactly.
///
/// The two State keys are named for a sharper reason than "no coercion exists".
/// A key is what a host READS and WRITES the reader's expansion and selection
/// through, so editing it field-by-field would re-point a live behaviour at a
/// different slot while the old one still held the state the reader had built
/// up. That is a whole-node act, not a field poke.
let private updateTree (field: string) (v: obj) (spec: TreeSpec<'Msg>) : UpdateResult<'Msg> =
    ignore v
    ignore spec

    match field with
    | "Items"
    | "ExpandedStateKey"
    | "SelectionStateKey" -> NotSupportedYet
    | _ -> UnknownField

let private updateEmbed (field: string) (v: obj) (spec: EmbedSpec) : UpdateResult<'Msg> =
    match field with
    | "Title" ->
        match coerceField JsonDecode.Coerce.tryTextSource v with
        | Ok x -> Updated(NodeKind.Embed { spec with Title = x })
        | Error msg -> TypeMismatch msg
    | "Src"
    | "AspectRatio"
    | "Permissions" -> NotSupportedYet
    | _ -> UnknownField

let private updateMedia (field: string) (v: obj) (spec: MediaSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Media(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Controls" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Controls = x }))
    | "Loop" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Loop = x }))
    // Phase 1110 - the transcript is an optional `TextSource`, so it takes the
    // `ImageSpec.Caption` shape exactly: a `null` clears it, a value sets it.
    // Attaching a transcript to a recording that shipped without one is squarely
    // the kind of edit `UpdateProp` exists for.
    | "Transcript" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Transcript = x }))
    | "Src"
    // Phase 1110 - `Tracks` is a list of records each holding a `Binding` and a
    // `TextSource`, so it takes the `ImageSpec.SrcSet` disposition: a real field
    // with no coercion from an untyped `obj`, which is `NotSupportedYet` and not
    // `UnknownField`. The distinction is the whole point of the split - an
    // author told the field does not exist looks for a different one, where an
    // author told it is not reachable this way reaches for `EditNode`.
    | "Tracks"
    | "Kind" -> NotSupportedYet
    | _ -> UnknownField

let private updateToast (field: string) (v: obj) (spec: ToastSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Toast(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Message" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Message = x }))
    | "Tone" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTone v
            |> Result.map (fun x -> { spec with Tone = x }))
    | "Dismissable" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Dismissable = x }))
    | "Open" -> NotSupportedYet
    | _ -> UnknownField

let private updateMath (field: string) (v: obj) (spec: MathSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Math(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Source" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryString v
            |> Result.map (fun x -> { spec with Source = x }))
    | "Display" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryMathDisplay v
            |> Result.map (fun x -> { spec with Display = x }))
    | _ -> UnknownField

let private updateCodeBlock (field: string) (v: obj) (spec: CodeBlockSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.CodeBlock(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Code" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryString v
            |> Result.map (fun x -> { spec with Code = x }))
    | "Language" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryString v
            |> Result.map (fun x -> { spec with Language = x }))
    | "LineNumbers" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with LineNumbers = x }))
    | "HighlightLines" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryIntList v
            |> Result.map (fun x -> { spec with HighlightLines = x }))
    | "Copyable" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Copyable = x }))
    | _ -> UnknownField

let private updateList (field: string) (v: obj) (spec: ListSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.List(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Items" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceList v
            |> Result.map (fun x -> { spec with Items = x }))
    | "Ordered" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Ordered = x }))
    | _ -> UnknownField

let private updateModal (field: string) (v: obj) (spec: ModalSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Modal(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Heading" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Heading = x }))
    | "Dismissable" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Dismissable = x }))
    // Phase 1119 — both take the plain wire-enum / wire-string coercion, the
    // `Orientation` and `Heading` disposition rather than `Open`'s: they are
    // ordinary decoded values with a coercion, so an `UpdateProp` switches a
    // surface between blocking and anchored, or re-points an anchor.
    | "Modality" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryModalityKind v
            |> Result.map (fun x -> { spec with Modality = x }))
    | "Anchor" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Anchor = x }))
    // `Open` is a Binding with no declared ReplaceBinding slot for Modal (a gap
    // worth closing separately); `Children` is the structural ops' surface;
    // `OnDismiss` is an Action.
    | "Open"
    | "Children"
    | "OnDismiss" -> NotSupportedYet
    | _ -> UnknownField

let private updateScrollArea (field: string) (v: obj) (spec: ScrollAreaSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.ScrollArea(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Orientation" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryScrollOrientation v
            |> Result.map (fun x -> { spec with Orientation = x }))
    | "MaxHeight" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryIntOption v
            |> Result.map (fun x -> { spec with MaxHeight = x }))
    | "MaxWidth" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryIntOption v
            |> Result.map (fun x -> { spec with MaxWidth = x }))
    | "Children" -> NotSupportedYet
    | _ -> UnknownField

let private updateChartTop (field: string) (v: obj) (spec: ChartSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Chart(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Kind" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryChartKind v
            |> Result.map (fun x -> { spec with Kind = x }))
    | "XField" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryString v
            |> Result.map (fun x -> { spec with XField = x }))
    | "YFields" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringList v
            |> Result.map (fun x -> { spec with YFields = x }))
    | "Title" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSourceOption v
            |> Result.map (fun x -> { spec with Title = x }))
    | "Stacked" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Stacked = x }))
    | "Source"
    | "OnPointClick" -> NotSupportedYet
    | _ -> UnknownField

let private updateGridTop (field: string) (v: obj) (spec: GridSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.DataGrid(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Editable" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Editable = x }))
    | "RowKeyField" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with RowKeyField = x }))
    // Phase 1473 — the grid's print-break declarations, on `Editable`'s
    // disposition for the same reason the container pair takes `Wrap`'s.
    | "KeepRowsTogether" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with KeepRowsTogether = x }))
    | "RepeatHeader" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with RepeatHeader = x }))
    // Phase 1125 — the export affordance, on the same disposition again: a
    // plain wire boolean with a coercion, so an `UpdateProp` turns the control
    // on and off exactly as it turns editing on and off.
    | "Exportable" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Exportable = x }))
    // Phase 934's row reorder, wired here by Phase 1646 — the same disposition
    // again, and the one grid behaviour an `UpdateProp` could not reach while
    // `keepRowsTogether` / `repeatHeader` / `exportable` on the same record
    // could. It is a plain wire boolean with a coercion, so an op turns the
    // reorder handles on and off exactly as it turns editing on and off.
    | "Reorderable" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Reorderable = x }))
    // `Columns` is addressed through the nested surface (`Columns[i].Label`);
    // `Source` is a ReplaceBinding slot; the rest are closures.
    | "Source"
    | "Columns"
    | "RowKey"
    | "OnRowClick"
    | "StaticRows" -> NotSupportedYet
    | _ -> UnknownField

let private updateMapTop (field: string) (v: obj) (spec: MapSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Map(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "CentreLatitude" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryFloat v
            |> Result.map (fun x -> { spec with CentreLatitude = x }))
    | "CentreLongitude" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryFloat v
            |> Result.map (fun x -> { spec with CentreLongitude = x }))
    | "Zoom" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryInt v
            |> Result.map (fun x -> { spec with Zoom = x }))
    | "Source"
    | "OnMarkerClick" -> NotSupportedYet
    | _ -> UnknownField

let private dispatchUpdateField (field: string) (v: obj) (kind: NodeKind<'Msg>) : UpdateResult<'Msg> =
    match kind with
    // -- Layout --
    | NodeKind.Box spec -> updateBox field v spec
    | NodeKind.SplitPanel spec -> updateSplitPanel field v spec
    | NodeKind.Tabs spec -> updateTabs field v spec
    | NodeKind.Stepper spec -> updateStepper field v spec
    | NodeKind.SummaryList spec -> updateSummaryList field v spec
    | NodeKind.Disclosure spec -> updateDisclosure field v spec
    | NodeKind.Modal spec -> updateModal field v spec
    | NodeKind.ScrollArea spec -> updateScrollArea field v spec
    // -- Display --
    | NodeKind.Heading spec -> updateHeading field v spec
    | NodeKind.Markdown spec -> updateMarkdown field v spec
    | NodeKind.Text spec -> updateText field v spec
    | NodeKind.Metric spec -> updateMetric field v spec
    | NodeKind.Badge spec -> updateBadge field v spec
    // Sparkline's omission is PRINCIPLED, not a to-do, and this comment is
    // load-bearing because the previous wording read as precedent and was
    // quoted as such by five later kinds. `SparklineSpec` has exactly one
    // field, `Source: Binding<float seq>`, which is a declared
    // `ReplaceBinding` slot. There is no field-shaped value here for
    // `UpdateProp` to set, so wiring it would add an arm that could only
    // ever refuse. Do NOT cite this as a reason to skip another kind:
    // check whether that kind has settable fields, which is a question
    // about that kind and not about this one.
    | NodeKind.Sparkline _ -> NotSupportedYet
    | NodeKind.Callout spec -> updateCallout field v spec
    | NodeKind.Progress spec -> updateProgress field v spec
    | NodeKind.Skeleton spec -> updateSkeleton field v spec
    | NodeKind.Icon spec -> updateIcon field v spec
    | NodeKind.LabelValueRow spec -> updateLabelValueRow field v spec
    | NodeKind.Fact spec -> updateFact field v spec
    | NodeKind.Link spec -> updateLink field v spec
    | NodeKind.Image spec -> updateImage field v spec
    | NodeKind.Media spec -> updateMedia field v spec
    | NodeKind.Embed spec -> updateEmbed field v spec
    | NodeKind.List spec -> updateList field v spec
    | NodeKind.Tree spec -> updateTree field v spec
    | NodeKind.Toast spec -> updateToast field v spec
    // The old justification here claimed the spec is "mostly literal
    // strings, not the bound surface UpdateProp targets". That had it
    // backwards: literal strings are exactly what UpdateProp sets
    // (`Markdown.Text`, `Heading.Text`), and "change the code in this
    // block" is an obvious edit. Wired.
    | NodeKind.CodeBlock spec -> updateCodeBlock field v spec
    | NodeKind.Math spec -> updateMath field v spec
    // Phase 524 — Drawing field-level UpdateProp not wired (a Drawing is a
    // whole-artefact swap via EditNode); whole-node swap remains available.
    | NodeKind.Drawing _ -> NotSupportedYet
    // -- Input --
    | NodeKind.Button spec -> updateButton field v spec
    | NodeKind.Select spec -> updateSelect field v spec
    | NodeKind.FileUpload spec -> updateFileUpload field v spec
    | NodeKind.Form spec -> updateForm field v spec
    // Filters carries a bare `FilterSpec list`, not a record, so it has no
    // top-level field surface at all — `Introspect.availableFields` already
    // reports `[]` for it, and the two agree.
    | NodeKind.Filters _ -> NotSupportedYet
    // -- Visualisation --
    | NodeKind.Chart spec -> updateChartTop field v spec
    | NodeKind.DataGrid spec -> updateGridTop field v spec
    | NodeKind.Map spec -> updateMapTop field v spec
    | NodeKind.Custom _ -> NotSupportedYet
    // ErrorBoundary's `Child` + `Fallback` are
    // Node subtrees, not field-shaped values — the AI swaps them via
    // EditNode (kind-level wholesale swap) rather than UpdateProp. No
    // field-level surface exists for the boundary.
    | NodeKind.ErrorBoundary _ -> NotSupportedYet
    // Switch (Phase 392): `StateKey` is a string and `Cases` / `Default` are
    // Node subtrees — field-level UpdateProp not wired, and (like ErrorBoundary)
    // the switch is opaque to the apply engine's structural walkers. Swap the
    // whole switch via EditNode.
    | NodeKind.Switch _ -> NotSupportedYet
    | NodeKind.FragmentDecl spec -> updateFragmentDecl field v spec
    | NodeKind.FragmentRef spec -> updateFragmentRef field v spec
    // Mount (§4o) is an opaque isolation boundary — no field-level UpdateProp
    // surface (the guest interior is a scope reference, not editable fields).
    // The whole node is swappable via EditNode; guest-side edits route through
    // the guest's own scoped apply engine, not the host's.
    | NodeKind.Mount _ -> NotSupportedYet

// ─── UpdateProp path parser (WIRE_FORMAT.md §3.4 grammar — Phase 364) ──────
//
//   path     := segment ( "." segment )*
//   segment  := field ( "[" index "]" )?
//   field    := [A-Za-z_][A-Za-z0-9_]*
//   index    := "0" | [1-9][0-9]*
//
// Hand-rolled (no regex) so the parse is byte-identical across .NET and
// Fable. Character classes are strict ASCII per the grammar — Unicode
// letters/digits are not field-name or index characters.

type private PathSeg = { Field: string; Index: int option }

let inline private isFieldStart (c: char) =
    (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c = '_'

let inline private isFieldChar (c: char) =
    isFieldStart c || (c >= '0' && c <= '9')

let inline private isAsciiDigit (c: char) = c >= '0' && c <= '9'

let private parseSegment (raw: string) : Result<PathSeg, string> =
    if raw.Length = 0 then
        Error "empty segment"
    else
        let bracket = raw.IndexOf '['
        let fieldPart = if bracket < 0 then raw else raw.Substring(0, bracket)

        if
            fieldPart.Length = 0
            || not (isFieldStart fieldPart[0])
            || not (fieldPart |> Seq.forall isFieldChar)
        then
            Error(sprintf "segment '%s' is not a field name" raw)
        elif bracket < 0 then
            Ok { Field = fieldPart; Index = None }
        else
            let indexPart = raw.Substring bracket

            if indexPart.Length < 3 || indexPart[indexPart.Length - 1] <> ']' then
                Error(sprintf "malformed index in segment '%s'" raw)
            else
                let digits = indexPart.Substring(1, indexPart.Length - 2)

                if digits.Length = 0 || not (digits |> Seq.forall isAsciiDigit) then
                    Error(sprintf "index in segment '%s' must be a non-negative decimal integer" raw)
                elif digits.Length > 1 && digits[0] = '0' then
                    Error(sprintf "index in segment '%s' has a leading zero" raw)
                else
                    match System.Int32.TryParse digits with
                    | true, n -> Ok { Field = fieldPart; Index = Some n }
                    | _ -> Error(sprintf "index in segment '%s' is out of range" raw)

let private parsePath (path: string) : Result<PathSeg list, string> =
    if System.String.IsNullOrWhiteSpace path then
        Error "empty path"
    else
        let rec loop acc remaining =
            match remaining with
            | [] -> Ok(List.rev acc)
            | raw :: rest ->
                match parseSegment raw with
                | Ok seg -> loop (seg :: acc) rest
                | Error reason -> Error reason

        loop [] (path.Split '.' |> Array.toList)

/// Canonicalise a path segment's field name to the PascalCase spelling the
/// per-kind matchers compare against.
///
/// Wire field names are camelCase — that is how every field of every node is
/// spelled on the wire, and how the didactic teaches them — whereas
/// `UpdateProp.path` was resolved against the F# record field names, which are
/// PascalCase. So `{"path":"subtext"}` was refused `FieldNotFound` whilst
/// `{"path":"Subtext"}` applied: an author following the wire format everywhere
/// else was punished for being consistent.
///
/// This is not a hypothetical. Two independent model families both emitted the
/// camelCase spelling against a `Metric` when asked to change a caption, and
/// both were refused; the asymmetry was ours, not theirs. Accepting the wire
/// spelling is purely WIDENING — upper-casing an already-upper first character
/// is the identity, so no path that previously resolved changes meaning, and
/// nothing that previously applied now applies differently.
let private canonicaliseField (field: string) : string =
    if field.Length = 0 || System.Char.IsUpper field[0] then
        field
    else
        string (System.Char.ToUpperInvariant field[0]) + field.Substring 1

/// Drop a redundant leading `kind.` segment.
///
/// `UpdateProp.path` is rooted INSIDE the node's kind spec — `"subtext"`, not
/// `"kind.subtext"` — but the wire nests those fields under a `kind` object
/// (`{"id":"…","kind":{"$type":"Metric","subtext":"…"}}`), so that rooting
/// convention is a fact about the op surface that the serialised tree gives no
/// hint of. An author who reads the JSON in front of them and addresses the field
/// by the path it actually occupies writes `kind.subtext`, and was refused.
///
/// That is not a hypothetical either: it is the exact shape one of the two model
/// families emitted, whilst the other emitted the unprefixed spelling. Both
/// readings are defensible, so both are accepted.
///
/// Unambiguous, because a node has no addressable top-level field named `Kind` —
/// `kind` IS the spec container, and the two nested `Kind` sub-fields that exist
/// (`Columns[i].Kind`, `Fields[i].Kind`) are closure-bearing and deliberately
/// never addressable. Only a LEADING segment is stripped, and only when
/// something follows it, so `Columns[0].Kind` is untouched.
let private stripKindPrefix (segs: PathSeg list) : PathSeg list =
    match segs with
    | { Field = "Kind"; Index = None } :: rest when not rest.IsEmpty -> rest
    | _ -> segs

// ─── UpdateProp nested dispatch — per-kind typed traversal (Phase 364) ─────
//
// The nested legs of the per-kind dispatch table: each resolves a parsed
// multi-segment path against the spec record with the same coercion
// discipline the top-level dispatch uses. No reflection — a kind gains
// nested addressing by adding an arm here + its patterns in
// `Introspect.availableNestedPaths` (the two must stay in sync; the hint
// quality is bounded by the pattern list). Closure-bearing sub-fields
// (Column.Value / Column.Kind / FormField.Kind) are never addressable.

type private NestedUpdate<'Msg> =
    | NestedUpdated of NodeKind<'Msg>
    | NestedFieldNotFound of failingSegment: string * availableAtSegment: string list
    | NestedMissingIndex of listField: string * count: int
    | NestedIndexOutOfRange of listField: string * count: int * requested: int
    | NestedNotSupported
    | NestedTypeMismatch of string

let private replaceAt (i: int) (item: 'a) (xs: 'a list) : 'a list =
    xs |> List.mapi (fun j x -> if j = i then item else x)

let private updateNestedGrid (segs: PathSeg list) (v: obj) (spec: GridSpec<'Msg>) : NestedUpdate<'Msg> =
    match segs with
    | { Field = "Columns"; Index = None } :: _ -> NestedMissingIndex("Columns", spec.Columns.Length)
    | { Field = "Columns"; Index = Some i } :: _ when i >= spec.Columns.Length ->
        NestedIndexOutOfRange("Columns", spec.Columns.Length, i)
    | [ { Field = "Columns"; Index = Some i }; { Field = leaf; Index = None } ] ->
        let col = spec.Columns[i]

        let rebuild c =
            NodeKind.DataGrid(
                { spec with
                    Columns = replaceAt i c spec.Columns }
            )

        match leaf with
        | "Label" ->
            match coerceField JsonDecode.Coerce.tryString v with
            | Ok x -> NestedUpdated(rebuild { col with Label = x })
            | Error msg -> NestedTypeMismatch msg
        | "Format" ->
            match coerceField JsonDecode.Coerce.tryCellFormat v with
            | Ok x -> NestedUpdated(rebuild { col with Format = x })
            | Error msg -> NestedTypeMismatch msg
        | "Width" ->
            match coerceField JsonDecode.Coerce.tryColumnWidth v with
            | Ok x -> NestedUpdated(rebuild { col with Width = x })
            | Error msg -> NestedTypeMismatch msg
        // Value / Kind are closure-bearing — never addressable.
        | "Value"
        | "Kind" -> NestedNotSupported
        | _ -> NestedFieldNotFound(leaf, [ "Label"; "Format"; "Width" ])
    | { Field = "Columns"; Index = Some _ } :: _ -> NestedNotSupported
    | { Field = f; Index = _ } :: _ -> NestedFieldNotFound(f, availableFields (NodeKind.DataGrid(spec)))
    | [] -> NestedNotSupported

let private updateNestedChart (segs: PathSeg list) (v: obj) (spec: ChartSpec<'Msg>) : NestedUpdate<'Msg> =
    match segs with
    | { Field = "YFields"; Index = None } :: _ -> NestedMissingIndex("YFields", spec.YFields.Length)
    | { Field = "YFields"; Index = Some i } :: _ when i >= spec.YFields.Length ->
        NestedIndexOutOfRange("YFields", spec.YFields.Length, i)
    | [ { Field = "YFields"; Index = Some i } ] ->
        // Indexed scalar leaf — the element IS the string value.
        match coerceField JsonDecode.Coerce.tryString v with
        | Ok x ->
            NestedUpdated(
                NodeKind.Chart(
                    { spec with
                        YFields = replaceAt i x spec.YFields }
                )
            )
        | Error msg -> NestedTypeMismatch msg
    | { Field = "YFields"; Index = Some _ } :: _ -> NestedNotSupported
    | { Field = f; Index = _ } :: _ -> NestedFieldNotFound(f, availableFields (NodeKind.Chart(spec)))
    | [] -> NestedNotSupported

let private updateNestedTabs (segs: PathSeg list) (v: obj) (spec: TabsSpec<'Msg>) : NestedUpdate<'Msg> =
    // TabHeaders is optional — an absent header list addresses like an empty
    // one (PositionOutOfRange with count 0 + an install-via-EditNode hint).
    let headers = spec.TabHeaders |> Option.defaultValue []

    match segs with
    | { Field = "TabHeaders"; Index = None } :: _ -> NestedMissingIndex("TabHeaders", headers.Length)
    | { Field = "TabHeaders"; Index = Some i } :: _ when i >= headers.Length ->
        NestedIndexOutOfRange("TabHeaders", headers.Length, i)
    | [ { Field = "TabHeaders"; Index = Some i }; { Field = leaf; Index = None } ] ->
        let hdr = headers[i]

        let rebuild h =
            NodeKind.Tabs(
                { spec with
                    TabHeaders = Some(replaceAt i h headers) }
            )

        match leaf with
        | "Label" ->
            match coerceField JsonDecode.Coerce.tryTextSource v with
            | Ok x -> NestedUpdated(rebuild { hdr with Label = x })
            | Error msg -> NestedTypeMismatch msg
        | "Icon" ->
            match coerceField JsonDecode.Coerce.tryIconSourceOption v with
            | Ok x ->
                // The TabHeader icon slot is a bare string since the swap; the
                // coercer's IconSource wrapper unwraps at this boundary.
                NestedUpdated(
                    rebuild
                        { hdr with
                            Icon = x |> Option.map (fun (IconSource s) -> s) }
                )
            | Error msg -> NestedTypeMismatch msg
        | "Disabled" ->
            // Optional typed binding; replacing it installs `Some`, mirroring
            // how Metric.Trend / Button.Disabled are set.
            match coerceField JsonDecode.Coerce.tryBindingBool v with
            | Ok x -> NestedUpdated(rebuild { hdr with Disabled = Some x })
            | Error msg -> NestedTypeMismatch msg
        | _ -> NestedFieldNotFound(leaf, [ "Label"; "Icon"; "Disabled" ])
    | { Field = "TabHeaders"; Index = Some _ } :: _ -> NestedNotSupported
    | { Field = f; Index = _ } :: _ -> NestedFieldNotFound(f, availableFields (NodeKind.Tabs(spec)))
    | [] -> NestedNotSupported

let private updateNestedForm (segs: PathSeg list) (v: obj) (spec: FormSpec<'Msg>) : NestedUpdate<'Msg> =
    match segs with
    | { Field = "Fields"; Index = None } :: _ -> NestedMissingIndex("Fields", spec.Fields.Length)
    | { Field = "Fields"; Index = Some i } :: _ when i >= spec.Fields.Length ->
        NestedIndexOutOfRange("Fields", spec.Fields.Length, i)
    | [ { Field = "Fields"; Index = Some i }; { Field = leaf; Index = None } ] ->
        let fld = spec.Fields[i]

        let rebuild f =
            NodeKind.Form(
                { spec with
                    Fields = replaceAt i f spec.Fields }
            )

        match leaf with
        | "Label" ->
            match coerceField JsonDecode.Coerce.tryTextSource v with
            | Ok x -> NestedUpdated(rebuild { fld with Label = x })
            | Error msg -> NestedTypeMismatch msg
        | "Required" ->
            match coerceField JsonDecode.Coerce.tryBool v with
            | Ok x -> NestedUpdated(rebuild { fld with Required = x })
            | Error msg -> NestedTypeMismatch msg
        | "Help" ->
            match coerceField JsonDecode.Coerce.tryTextSourceOption v with
            | Ok x -> NestedUpdated(rebuild { fld with Help = x })
            | Error msg -> NestedTypeMismatch msg
        // Id is the form-store key (rewiring it silently breaks onChange
        // routing); Kind is closure-bearing. Neither is addressable.
        | "Id"
        | "Kind" -> NestedNotSupported
        | _ -> NestedFieldNotFound(leaf, [ "Label"; "Required"; "Help" ])
    | { Field = "Fields"; Index = Some _ } :: _ -> NestedNotSupported
    | { Field = f; Index = _ } :: _ -> NestedFieldNotFound(f, availableFields (NodeKind.Form(spec)))
    | [] -> NestedNotSupported

let private dispatchNestedUpdate (segs: PathSeg list) (v: obj) (kind: NodeKind<'Msg>) : NestedUpdate<'Msg> =
    match kind with
    | NodeKind.DataGrid(spec) -> updateNestedGrid segs v spec
    | NodeKind.Chart(spec) -> updateNestedChart segs v spec
    | NodeKind.Tabs(spec) -> updateNestedTabs segs v spec
    | NodeKind.Form(spec) -> updateNestedForm segs v spec
    | _ -> NestedNotSupported

// ─── ReplaceBinding dispatch — per spec-record Binding-typed slots ─────────

let private replaceBindingMetric
    (slot: string)
    (b: Binding<obj>)
    (spec: MetricSpec)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        | "Value" ->
            Ok(
                NodeKind.Metric(
                    { spec with
                        Value = castBinding JsonDecode.Coerce.defaultFloat b }
                )
            )
        | "Trend" ->
            Ok(
                NodeKind.Metric(
                    { spec with
                        Trend = Some(castBinding JsonDecode.Coerce.defaultFloat b) }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.Metric(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Metric.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Metric"
                    AvailableFields = [ "Value"; "Trend" ] }
        )

let private replaceBindingSparkline
    (slot: string)
    (b: Binding<obj>)
    (spec: SparklineSpec)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        | "Source" ->
            Ok(
                NodeKind.Sparkline(
                    { spec with
                        Source = castBinding JsonDecode.Coerce.defaultFloatList b }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.Sparkline(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Sparkline.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Sparkline"
                    AvailableFields = [ "Source" ] }
        )

let private replaceBindingLabelValueRow
    (slot: string)
    (b: Binding<obj>)
    (spec: LabelValueRowSpec)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        | "Value" ->
            Ok(
                NodeKind.LabelValueRow(
                    { spec with
                        Value = castBinding JsonDecode.Coerce.defaultFloat b }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.LabelValueRow(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match LabelValueRow.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "LabelValueRow"
                    AvailableFields = [ "Value" ] }
        )

let private replaceBindingProgress
    (slot: string)
    (b: Binding<obj>)
    (spec: ProgressSpec)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        | "Fraction" ->
            Ok(
                NodeKind.Progress(
                    { spec with
                        Fraction = castBinding JsonDecode.Coerce.defaultFloat b }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.Progress(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Progress.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Progress"
                    AvailableFields = [ "Fraction" ] }
        )

let private replaceBindingStepper
    (slot: string)
    (b: Binding<obj>)
    (spec: StepperSpec<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        | "ActiveStep" ->
            Ok(
                NodeKind.Stepper(
                    { spec with
                        ActiveStep = castBinding JsonDecode.Coerce.defaultInt b }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.Stepper(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Stepper.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Stepper"
                    AvailableFields = [ "ActiveStep" ] }
        )

let private replaceBindingGrid
    (slot: string)
    (b: Binding<obj>)
    (spec: GridSpec<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        | "Source" -> Ok(NodeKind.DataGrid({ spec with Source = castRows b }))
        | _ -> Error(slotNotFound (NodeKind.DataGrid(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Grid.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Grid"
                    AvailableFields = [ "Source" ] }
        )

let private replaceBindingChart
    (slot: string)
    (b: Binding<obj>)
    (spec: ChartSpec<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        | "Source" -> Ok(NodeKind.Chart({ spec with Source = castRows b }))
        | _ -> Error(slotNotFound (NodeKind.Chart(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Chart.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Chart"
                    AvailableFields = [ "Source" ] }
        )

let private replaceBindingMap
    (slot: string)
    (b: Binding<obj>)
    (spec: MapSpec<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        | "Source" ->
            Ok(
                NodeKind.Map(
                    { spec with
                        Source = castBinding JsonDecode.Coerce.defaultMarkers b }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.Map(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Map.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Map"
                    AvailableFields = [ "Source" ] }
        )

let private replaceBindingButton
    (slot: string)
    (b: Binding<obj>)
    (spec: ButtonSpec<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        // `Disabled` is an optional typed binding; replacing it installs
        // `Some`, mirroring how `Metric.Trend` / `Tabs.ActiveTag` are set.
        | "Disabled" ->
            Ok(
                NodeKind.Button(
                    { spec with
                        Disabled = Some(castBinding JsonDecode.Coerce.defaultBool b) }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.Button(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Button.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Button"
                    AvailableFields = [ "Disabled" ] }
        )

let private replaceBindingSelect
    (slot: string)
    (b: Binding<obj>)
    (spec: SelectSpec<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        | "Source" ->
            Ok(
                NodeKind.Select(
                    { spec with
                        Source = castBinding JsonDecode.Coerce.defaultSelectOptions b }
                )
            )
        // Phase 1962 — a multi-select has no `Value` slot (it carries
        // `Values`), so binding one there is refused rather than installed.
        | "Value" when not spec.Multiple ->
            Ok(
                NodeKind.Select(
                    { spec with
                        Value = Some(castBinding JsonDecode.Coerce.defaultString b) }
                )
            )
        // Phase 130: optional bound disabled-state; replacing it installs
        // `Some`, mirroring Button.Disabled / Metric.Trend.
        | "Disabled" ->
            Ok(
                NodeKind.Select(
                    { spec with
                        Disabled = Some(castBinding JsonDecode.Coerce.defaultBool b) }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.Select(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Select.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Select"
                    AvailableFields = [ "Source"; "Value"; "Disabled" ] }
        )

let private replaceBindingForm
    (slot: string)
    (b: Binding<obj>)
    (spec: FormSpec<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        // Phase 130: optional bound form-level disabled-state; replacing it
        // installs `Some`, mirroring Button.Disabled.
        | "Disabled" ->
            Ok(
                NodeKind.Form(
                    { spec with
                        Disabled = Some(castBinding JsonDecode.Coerce.defaultBool b) }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.Form(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Form.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Form"
                    AvailableFields = [ "Disabled" ] }
        )

let private replaceBindingFileUpload
    (slot: string)
    (b: Binding<obj>)
    (spec: FileUploadSpec<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        // Phase 130: optional bound disabled-state; replacing it installs
        // `Some`, mirroring Button.Disabled.
        | "Disabled" ->
            Ok(
                NodeKind.FileUpload(
                    { spec with
                        Disabled = Some(castBinding JsonDecode.Coerce.defaultBool b) }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.FileUpload(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match FileUpload.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "FileUpload"
                    AvailableFields = [ "Disabled" ] }
        )

let private replaceBindingTabs
    (slot: string)
    (b: Binding<obj>)
    (spec: TabsSpec<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        | "ActiveIndex" ->
            Ok(
                NodeKind.Tabs(
                    { spec with
                        ActiveIndex = castBinding JsonDecode.Coerce.defaultInt b }
                )
            )
        // ActiveTag is an optional typed-tag overlay binding; replacing it
        // installs `Some`, mirroring how `Metric.Trend` is set.
        | "ActiveTag" ->
            Ok(
                NodeKind.Tabs(
                    { spec with
                        ActiveTag = Some(castBinding JsonDecode.Coerce.defaultString b) }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.Tabs(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Tabs.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Tabs"
                    AvailableFields = [ "ActiveIndex"; "ActiveTag" ] }
        )

let private replaceBindingDisclosure
    (slot: string)
    (b: Binding<obj>)
    (spec: DisclosureSpec<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    try
        match slot with
        // `Open` is dual-surface (also an UpdateProp field via
        // `updateDisclosure`); ReplaceBinding is the semantically-correct
        // path for swapping the controlled-open binding.
        | "Open" ->
            Ok(
                NodeKind.Disclosure(
                    { spec with
                        Open = castBinding JsonDecode.Coerce.defaultBool b }
                )
            )
        | _ -> Error(slotNotFound (NodeKind.Disclosure(spec)) (NodeId "_") slot)
    with ex when isCastMismatch ex ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match Disclosure.%s expected type: %s" slot ex.Message)
                { ApplyHint.empty with
                    NodeKind = Some "Disclosure"
                    AvailableFields = [ "Open" ] }
        )

let private dispatchReplaceBinding
    (slot: string)
    (b: Binding<obj>)
    (kind: NodeKind<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    match kind with
    | NodeKind.Metric(spec) -> replaceBindingMetric slot b spec
    | NodeKind.Sparkline(spec) -> replaceBindingSparkline slot b spec
    | NodeKind.Progress(spec) -> replaceBindingProgress slot b spec
    | NodeKind.LabelValueRow(spec) -> replaceBindingLabelValueRow slot b spec
    | NodeKind.Stepper(spec) -> replaceBindingStepper slot b spec
    | NodeKind.Tabs(spec) -> replaceBindingTabs slot b spec
    | NodeKind.Disclosure(spec) -> replaceBindingDisclosure slot b spec
    | NodeKind.Button(spec) -> replaceBindingButton slot b spec
    | NodeKind.Select(spec) -> replaceBindingSelect slot b spec
    | NodeKind.Form(spec) -> replaceBindingForm slot b spec
    | NodeKind.FileUpload(spec) -> replaceBindingFileUpload slot b spec
    | NodeKind.DataGrid(spec) -> replaceBindingGrid slot b spec
    | NodeKind.Chart(spec) -> replaceBindingChart slot b spec
    | NodeKind.Map(spec) -> replaceBindingMap slot b spec
    | _ -> Error(slotNotFound kind (NodeId "_") slot)

// ─── Core.Ops delegation (Phase 379) ───────────────────────────────────────
// The structural-five legs (InsertChild / RemoveNode / MoveNode / ReorderChildren,
// plus a Batch's structural members via the applyOne fold) run through
// `Fuaran.Core.Ops` at runtime rather than a second hand-rolled tree walker: UI's
// `Node<'Msg>` is a homogeneous-at-the-protocol-level tree, so it presents the Core
// `NodeWitness` / `IdWitness` and Core's certified skeleton engine does the surgery.
// The per-kind vertical (UpdateProp / ReplaceBinding / EditNode / UpdateStyle /
// UpdateState) and the whole-tree op (ReplaceRoot) stay UI-owned — that is domain
// slice, not skeleton. `Node<'Msg>` needs no `: equality` here: Core.Ops compares
// only ids (via the IdWitness), never whole nodes — node equality is a
// conformance-law concern, bridged test-side in CoreAdoptionTests.
//
// The Core rejection envelope is total but coarser than UI's §4d `ApplyError`; the
// per-op mappers below translate each `Rejection` back onto the UI code + hints,
// re-deriving the kind-aware hint (`kindName`, available fields) from `root`. The
// two UI-specific legalities Core does not model as distinct codes — the
// move-into-self / move-into-descendant distinction, and ReorderChildren on a
// childless leaf — are preserved by cheap pre-checks (containment legality stays
// domain-side, exactly as CanHold does).

let private coreIdw: Fuaran.Core.IdWitness<NodeId> = idWitness

/// The first id `incoming` would duplicate if grafted into `root` — one `root`
/// already holds or one `incoming` repeats within itself — over the KEYED walk
/// on both sides (Core's `Tree.graftWellFormedKeyed` under the tier's
/// `keyedWitness`), so an id held in a switch case, an error-boundary arm, a
/// state alternative or a slot argument is seen wherever it sits.
let private graftCollision (root: Node<'Msg>) (incoming: Node<'Msg>) : NodeId option =
    match Fuaran.Core.Tree.graftWellFormedKeyed nodeWitness keyedWitness coreIdw incoming root with
    | Fuaran.Core.Tree.RepeatedId dup -> Some dup
    | Fuaran.Core.Tree.Structural -> None

// ─── Non-structural addressing (Phase 1666) ────────────────────────────────
//
// `applyStructural` is recursive now, and this is the whole of what that buys.
//
// Everything below reads ONE existing lens (`Introspect.nonStructuralPositions`
// / `replaceNonStructuralPosition`, the read and write halves of the same
// match), so nothing here adds a traversal or a second notion of what a
// non-structural position is. Two halves, and they are different problems:
//
//  * BELOW a position — the op's addressed nodes all live inside one keyed
//    position's subtree. That is ordinary structural surgery at their own
//    parent, and the only thing that was missing is a DESCENT: run the same op
//    against the subtree and write the rewritten subtree back through the lens.
//    The position's arity never changes, which is exactly the case the
//    positional lens supports, so this is a reuse rather than a widening — and
//    notably NOT a widening of the structural `NodeWitness` handed to Core,
//    which would be unsafe (Core rebuilds through the same function, and
//    `ReorderChildren`'s permutation check would start demanding
//    non-structural ids). Core reaches keyed positions through the separate
//    `keyedWitness` instead.
//
//  * AT a position, or ACROSS two of them — the arity would have to change, or
//    a subtree would have to cross a boundary the lens cannot express in one
//    write. Refused, by name, with `PositionNotStructural`.
//
// What this replaces is a WRONG answer rather than a missing feature: the engine
// said `NodeNotFound` for nodes `findNode` reaches and `UpdateProp` edits.
//
// FGP 5 is satisfied structurally rather than by a new code path: a descended
// op returns an ordinary `Ok tree` from `applyOne`, so it reaches
// `OpOutcome.ofApplyResult`, the telemetry sink and the op-stream persist
// wrapper by exactly the path every other apply takes, and a replay of the
// recorded stream re-applies the same op against the same tree.

let private positionNotStructural (slot: string) (message: string) : ApplyError =
    { Code = ApplyErrorCode.PositionNotStructural slot
      Message = message
      Hint =
        { ApplyHint.empty with
            Suggestion =
                Some(
                    sprintf
                        "'%s' is a keyed position, not an ordered child list. EditNode its holder to replace the whole position, or address a node BELOW it — those apply normally."
                        slot
                ) } }

/// The four structural ops `Fuaran.Core.Ops` applies, as their own type, so
/// the structural path is total over exactly what reaches it (Phase 2064: it
/// took any `TreeOp` and carried a `failwith` arm for the seven that never do).
[<RequireQualifiedAccess>]
type private StructuralOp<'Msg> =
    | InsertChild of parentId: NodeId * child: Node<'Msg>
    | RemoveNode of target: NodeId
    | MoveNode of target: NodeId * newParentId: NodeId
    | ReorderChildren of parentId: NodeId * newOrder: NodeId list

    /// The `TreeOp` this is — for the projections `TreeOp` owns.
    member this.TreeOp: TreeOp<'Msg> =
        match this with
        | StructuralOp.InsertChild(parentId, child) -> TreeOp.InsertChild(parentId, child)
        | StructuralOp.RemoveNode target -> TreeOp.RemoveNode target
        | StructuralOp.MoveNode(target, newParentId) -> TreeOp.MoveNode(target, newParentId)
        | StructuralOp.ReorderChildren(parentId, newOrder) -> TreeOp.ReorderChildren(parentId, newOrder)

/// The op's addressed node ids, in the order the op names them — one or two —
/// the op's `TreeOp.targets` (Phase 2044: projected, not matched here).
let private structuralOpTargets (op: StructuralOp<'Msg>) : NodeId list = Fuaran.UI.Ops.TreeOp.targets op.TreeOp

let rec private applyStructural (op: StructuralOp<'Msg>) (root: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    // ── Phase 1666 — descend through a non-structural position, or refuse ──
    //
    // Runs BEFORE the dispatch below, because a node inside a keyed position is
    // invisible to Core's walk and every rejection it could produce would be a
    // misdiagnosis. `structuralOpTargets` names the one or two ids the op
    // addresses; each is classified by `nonStructuralAncestor`, which answers
    // `None` both for a structurally-reachable id and for an absent one — the
    // second is left to the dispatch below, which already reports it correctly.
    let located =
        structuralOpTargets op |> List.map (fun id -> id, nonStructuralAncestor id root)

    let insidePositions =
        located
        |> List.choose (fun (id, loc) -> loc |> Option.map (fun (h, label, sub, isAt) -> id, h, label, sub, isAt))

    // §4g, before anything descends. `applyStructuralHere` hands Core whatever
    // root it is given, so on a descent that root is the POSITION'S SUBTREE and
    // an incoming id colliding elsewhere in the whole tree would be accepted.
    // The check belongs here, where the whole tree is still in hand, and it is
    // Core's own keyed graft check rather than a second walk.
    let incomingCollision =
        match op with
        | StructuralOp.InsertChild(_, child) when not (List.isEmpty insidePositions) -> graftCollision root child
        | _ -> None

    match incomingCollision, insidePositions with
    | Some dup, _ -> Error(duplicateNodeId dup)
    // Nothing addressed sits inside a keyed position — today's path exactly.
    | None, [] -> applyStructuralHere op root
    | None, inside ->
        // Every addressed id must sit inside the SAME position, or there is no
        // single subtree the op can be run against. A `MoveNode` from one
        // position to another, or between a position and the structural spine,
        // lands here — one write through an arity-preserving lens cannot express
        // it, and inventing a two-write form would be a wire decision.
        let distinctHolders =
            inside |> List.map (fun (_, h, label, _, _) -> h, label) |> List.distinct

        if List.length distinctHolders > 1 || List.length inside <> List.length located then
            let slots = distinctHolders |> List.map snd |> String.concat ", "

            Error(
                positionNotStructural
                    (distinctHolders |> List.head |> snd)
                    (sprintf
                        "The op addresses nodes on opposite sides of a keyed position (%s) — a structural op cannot cross one, because the position holds a single node rather than an ordered list."
                        slots)
            )
        else
            let _, holder, label, sub, _ = List.head inside

            // The ARITY guard. Removing or moving the position's own node would
            // leave the position empty, and several of these positions cannot
            // express absence at all.
            let atPositionRoot =
                inside
                |> List.exists (fun (id, _, _, _, isAt) ->
                    isAt
                    && match op with
                       | StructuralOp.RemoveNode t -> t = id
                       | StructuralOp.MoveNode(t, _) -> t = id
                       | _ -> false)

            if atPositionRoot then
                Error(
                    positionNotStructural
                        label
                        (sprintf
                            "Node '%s' IS the '%s' position — removing or moving it would leave that position empty, which its holder cannot express."
                            (match List.head (structuralOpTargets op) with
                             | NodeId s -> s)
                            label)
                )
            else
                // Descend: the same op against the position's subtree, written
                // back through the lens. One level per call, so a position
                // nested inside a position resolves by the next recursion.
                applyStructural op sub
                |> Result.bind (fun rewritten ->
                    let write (h: Node<'Msg>) =
                        replaceNonStructuralPosition h label rewritten |> Option.defaultValue h

                    match mapNode holder write root with
                    | Some updated -> Ok updated
                    | None -> Error(nodeNotFound holder))

/// The structural five against the root it is HANDED — Core's engine, the UI
/// error mapping, and nothing about non-structural positions. Called by
/// `applyStructural` with the whole tree in the ordinary case, and with a keyed
/// position's subtree on a descent; it cannot tell the difference, which is what
/// makes the descent a reuse rather than a second engine.
and private applyStructuralHere (op: StructuralOp<'Msg>) (root: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    let nodew = nodeWitness<'Msg>

    // A Layout holds children; every Display / Input / Visualisation leaf does not.
    let canHold (n: Node<'Msg>) = getChildren n.Kind |> Option.isSome

    // `NotAContainer` against an existing parent → UI's kind-aware ChildlessKind.
    let childlessOrParent (pid: NodeId) : ApplyError =
        match findNode pid root with
        | Some n -> childlessKind n.Kind pid
        | None -> parentNotFound pid

    let unmapped (rej: Fuaran.Core.Rejection<NodeId>) : ApplyError =
        kindMismatch (sprintf "Structural op rejected: %A" rej) ApplyHint.empty

    let run (coreOp: Fuaran.Core.SkeletonOp<Node<'Msg>, NodeId>) (mapRej: Fuaran.Core.Rejection<NodeId> -> ApplyError) =
        // The KEYED engine (fuaran-core Phase 286): it locates through every
        // position `keyedWitness` declares and edits through `nodew.Children`,
        // so its duplicate-id refusal sees a switch case, an error-boundary
        // arm, a state alternative and a slot argument on BOTH sides of a
        // graft — the check the tier used to run as its own pre-pass.
        match Fuaran.Core.Ops.apply Policy.none (OpScope.keyed keyedWitness canHold nodew coreIdw) coreOp root with
        | Ok updated -> Ok updated
        | Error rej -> Error(mapRej rej)

    match op with
    | StructuralOp.InsertChild(parentId, child) ->
        run (Fuaran.Core.SkeletonOp.InsertChild(parentId, child)) (fun rej ->
            match rej with
            | Fuaran.Core.Rejection.DuplicateId id -> duplicateNodeId id
            | Fuaran.Core.Rejection.NotAContainer _ -> childlessOrParent parentId
            | Fuaran.Core.Rejection.UnknownNode _ -> parentNotFound parentId
            | other -> unmapped other)

    | StructuralOp.RemoveNode target ->
        run (Fuaran.Core.SkeletonOp.RemoveNode target) (fun rej ->
            match rej with
            | Fuaran.Core.Rejection.CannotRemoveRoot ->
                kindMismatch
                    "Cannot RemoveNode the root."
                    { ApplyHint.empty with
                        Suggestion = Some "Compose a new tree instead of removing the root." }
            | Fuaran.Core.Rejection.UnknownNode _ -> nodeNotFound target
            | other -> unmapped other)

    | StructuralOp.ReorderChildren(parentId, newOrder) ->
        // Core's reorder validator has no container check — a leaf presents empty
        // children, so a non-empty reorder would surface as ReorderMismatch rather
        // than UI's ChildlessKind. Preserve the domain contract with a pre-check.
        match findNode parentId root with
        | Some parent when Option.isNone (getChildren parent.Kind) -> Error(childlessKind parent.Kind parentId)
        | _ ->
            run (Fuaran.Core.SkeletonOp.ReorderChildren(parentId, newOrder)) (fun rej ->
                match rej with
                | Fuaran.Core.Rejection.UnknownNode _ -> parentNotFound parentId
                | Fuaran.Core.Rejection.ReorderMismatch(_, expected, _) -> orderingMismatch parentId expected
                | other -> unmapped other)

    | StructuralOp.MoveNode(target, newParentId) ->
        // Preserve UI's self / cycle codes+messages, which Core collapses into
        // WouldNestUnderSelf/CannotRemoveRoot and checks in a different order than
        // its canHold gate. After these two pre-checks Core sees only existence /
        // container / index failures on the remove-then-insert it performs.
        if target = newParentId then
            Error(
                kindMismatch
                    "Cannot move a node into itself."
                    { ApplyHint.empty with
                        Suggestion = Some "Pick a different newParentId." }
            )
        elif isAncestorOf target newParentId root then
            Error(
                kindMismatch
                    "Cannot move a node into its own descendant (would create a cycle)."
                    { ApplyHint.empty with
                        Suggestion = Some "Pick a newParentId outside the target's subtree." }
            )
        else
            run (Fuaran.Core.SkeletonOp.MoveNode(target, newParentId)) (fun rej ->
                match rej with
                | Fuaran.Core.Rejection.NotAContainer _ -> childlessOrParent newParentId
                | Fuaran.Core.Rejection.UnknownNode(id, _) ->
                    if id = target then
                        nodeNotFound target
                    else
                        parentNotFound newParentId
                | other -> unmapped other)

// ─── Single-op apply ───────────────────────────────────────────────────────

/// The shared `LimitExceeded` refusal (WIRE_FORMAT 21): a tree-shape breach
/// carries the flattening suggestion, a field bound (Phase 1925) its own.
let private limitExceededWith (suggestion: string) (message: string) : ApplyError =
    { Code = ApplyErrorCode.LimitExceeded
      Message = message
      Hint =
        { ApplyHint.empty with
            Suggestion = Some suggestion } }

let private limitExceeded (message: string) : ApplyError =
    limitExceededWith
        "Flatten the nesting, or split the emission across trees — the resulting tree would not decode on any host, including this one."
        message

/// Resolve `target` and rewrite it in ONE pass (Phase 2060): Core's
/// `Tree.updateNode` over the keyed walk (`Introspect.mapNode`), with `rewrite`
/// handed the node exactly as the tree holds it. `rewrite` answers the
/// replacement or refuses; a refusal is the op's answer and the tree is left as
/// it was. An absent target is `NodeNotFound`.
///
/// Until 2060 the field ops located the node with `findNode` and then walked
/// the tree again with `mapNode` to write it, carrying an unreachable
/// `NodeNotFound` arm for a node the first walk had just found.
let private rewriteNode
    (target: NodeId)
    (rewrite: Node<'Msg> -> Result<Node<'Msg>, ApplyError>)
    (root: Node<'Msg>)
    : Result<Node<'Msg>, ApplyError> =
    let refusal = ref None

    let write (node: Node<'Msg>) =
        match rewrite node with
        | Ok rewritten -> rewritten
        | Error err ->
            refusal.Value <- Some err
            node

    match mapNode target write root, refusal.Value with
    | None, _ -> Error(nodeNotFound target)
    | Some _, Some err -> Error err
    | Some updated, None -> Ok updated

/// `rewriteNode` for an edit that cannot refuse.
let private setNode (target: NodeId) (edit: Node<'Msg> -> Node<'Msg>) (root: Node<'Msg>) =
    rewriteNode target (edit >> Ok) root

// ─── Kept members under an op (WIRE_FORMAT §15.8, Phase 2880; D45 q4) ───────
//
// A node's kept members are keyed by their path inside the node. An op that writes a
// declared member replaces its whole value, so the entries under it go, and the op's own
// value brings the entries its bytes carried: the op's slot (`KeptOp`) for a record or a
// kind it carries, the value itself for an `UpdateProp` wire value. `EditNode` replaces the
// kind's entries with the new kind's. The structural ops touch no entry of a parent: a child
// node holds its own, and no structural op rebuilds a list that holds no nodes, so no entry
// is ever re-keyed. No op names a kept member: `UpdateProp` resolves only declared fields.

type private Kept = (PathSegment list * JVal) list

/// The op slot's entries under `prefix`, re-rooted at it.
let private keptUnder (prefix: PathSegment list) (kept: Kept) : Kept =
    let n = List.length prefix

    kept
    |> List.choose (fun (p, v) ->
        if List.length p > n && List.truncate n p = prefix then
            Some(List.skip n p, v)
        else
            None)

/// Replace the node's entries under `prefix` with `replacement`.
let private rekeep (prefix: PathSegment list) (replacement: Kept) (n: Node<'Msg>) : Node<'Msg> =
    if replacement.IsEmpty && Fuaran.UI.HostPrelude.KeptMembers.isEmpty n.KeptMembers then
        n
    else
        { n with
            KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.replaceUnder prefix replacement n.KeptMembers }

/// The declared wire member a PascalCase op path segment names on an object of `members`,
/// and its shape: `idl.json`'s own spelling, so the entries under it are found exactly.
let private wireMember
    (members: (string * WireShapes.Shape) list)
    (field: string)
    : (string * WireShapes.Shape) option =
    members
    |> List.tryFind (fun (name, _) -> System.String.Equals(name, field, System.StringComparison.OrdinalIgnoreCase))

/// The wire path inside the node of the member an `UpdateProp` (or a `ReplaceBinding` slot)
/// writes, and that member's declared shape, resolved through the declared-member table from
/// the target's kind. `None` when a segment is not declared there.
let private writtenMember (kind: NodeKind<'Msg>) (segs: PathSeg list) : (PathSegment list * WireShapes.Shape) option =
    let rec walk (members: (string * WireShapes.Shape) list) (segs: PathSeg list) (acc: PathSegment list) =
        match segs with
        | [] -> None
        | seg :: rest ->
            match wireMember members seg.Field with
            | None -> None
            | Some(name, shape) ->
                let acc = PathSegment.Key name :: acc

                let acc, shape =
                    match seg.Index, shape with
                    | Some i, WireShapes.Shape.List item -> PathSegment.Index i :: acc, Some item
                    | Some _, _ -> acc, None
                    | None, s -> acc, Some s

                match rest, shape with
                | [], Some s -> Some(List.rev acc, s)
                | [], None -> None
                | _, Some(WireShapes.Shape.Record r) ->
                    match Map.tryFind r WireShapes.records with
                    | Some inner -> walk inner rest acc
                    | None -> None
                | _ -> None

    Map.tryFind (Fuaran.UI.KindPolicy.wireKindName kind) WireShapes.kinds
    |> Option.bind (fun members -> walk members segs [ PathSegment.Key "kind" ])

/// The written member's typed encoding in `written`, at its wire path `at`, encoded only when
/// a default is to be judged.
let private typedAt (written: Node<'Msg>) (at: PathSegment list) : Lazy<JVal option> =
    lazy (JsonDecode.jvalAt at (Fuaran.UI.Generated.encodeNodeJson written))

/// What an `UpdateProp` value brings: the undeclared members of a structured wire value,
/// against the declared shape of the member it is written to, and the defaults the field's
/// decode rule could not read (§5, Phase 2926), against the member as written. A native
/// value brings none.
let private keptOfValue (shape: WireShapes.Shape) (typed: Lazy<JVal option>) (value: PropValue) : Kept =
    match shape, value with
    | WireShapes.Shape.Leaf, _
    | _, PropValue.Native _ -> []
    | s, PropValue.Wire jv -> JsonDecode.keptInValue s typed jv

/// What a `ReplaceBinding` brings besides its binding's kept members: a default the slot's
/// decode rule could not read (§5, Phase 2926), which the written binding does not hold, is
/// carried as written at the binding's `defaultValue`.
let private carriedOfBinding (b: Binding<obj>) (typed: Lazy<JVal option>) : Kept =
    let carried tag (dv: obj) =
        match typed.Value with
        | Some(JObj members) when
            List.contains ("$type", JStr tag) members
            && not (List.exists (fst >> (=) "defaultValue") members)
            ->
            JsonDecode.Coerce.carriedDefault dv
            |> Option.map (fun jv -> [ PathSegment.Key "defaultValue" ], jv)
            |> Option.toList
        | _ -> []

    match b with
    | Binding.State(_, Some dv) -> carried "State" dv
    | Binding.Filter(_, Some dv) -> carried "Filter" dv
    | Binding.Selection(_, _, Some dv, _) -> carried "Selection" dv
    | _ -> []

/// One op, with the op's kept-member slot (`[]` for an op an author built). The block above
/// says what each op does to a node's kept members.
let rec private applyOne (kept: Kept) (op: TreeOp<'Msg>) (root: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    match op with
    | TreeOp.EditNode(target, newKind) ->
        let brought = keptUnder [ PathSegment.Key "newKind" ] kept

        setNode target (fun n -> { n with Kind = newKind } |> rekeep [ PathSegment.Key "kind" ] brought) root

    | TreeOp.UpdateProp(target, path, value) ->
        let v = PropValue.toObj value

        match parsePath path with
        | Error reason ->
            // Grammar violation. Resolve the target (when present) purely to
            // enrich the hint with the kind's addressable paths.
            let resolvedKind = findNode target root |> Option.map _.Kind
            Error(pathInvalidWith path reason resolvedKind)
        | Ok rawSegs ->
            // Accept the camelCase wire spelling of every segment, top-level and
            // nested alike (see `canonicaliseField`). Applied here rather than in
            // `parsePath` so the grammar diagnostics above still quote exactly
            // what the author wrote.
            let segs =
                rawSegs
                |> List.map (fun seg ->
                    { seg with
                        Field = canonicaliseField seg.Field })
                |> stripKindPrefix

            root
            |> rewriteNode target (fun targetNode ->
                // The written member's entries go, and the value brings its own (§15.8).
                let finish newKind =
                    let written = { targetNode with Kind = newKind }

                    match writtenMember targetNode.Kind segs with
                    | Some(at, shape) -> Ok(rekeep at (keptOfValue shape (typedAt written at) value) written)
                    | None -> Ok written

                let valueTypeMismatch (detail: string) =
                    Error(
                        kindMismatch
                            (sprintf
                                "UpdateProp value for '%s' on node '%s' does not match the field's expected type: %s"
                                path
                                (match target with
                                 | NodeId s -> s)
                                detail)
                            { ApplyHint.empty with
                                NodeKind = Some(kindName targetNode.Kind)
                                AvailableFields = availableFields targetNode.Kind }
                    )

                match segs with
                | [ { Field = field; Index = None } ] ->
                    // Top-level path — the original per-kind field dispatch.
                    match dispatchUpdateField field v targetNode.Kind with
                    | Updated newKind -> finish newKind
                    | UnknownField ->
                        let otherNodes = nodesWithField field root |> List.filter (fun id -> id <> target)

                        Error(fieldNotFound targetNode.Kind target field otherNodes)
                    | NotSupportedYet -> Error(pathNotSupportedYet targetNode.Kind target field)
                    | TypeMismatch detail -> valueTypeMismatch detail
                    | OverLimit detail ->
                        Error(
                            limitExceededWith
                                "Set a value inside the bound — the resulting tree would not decode on any host, including this one."
                                (sprintf
                                    "UpdateProp value for '%s' on node '%s' is past a wire limit: %s"
                                    path
                                    (match target with
                                     | NodeId s -> s)
                                    detail)
                        )
                | _ ->
                    // Nested path (Phase 364) — the per-kind typed traversal.
                    match dispatchNestedUpdate segs v targetNode.Kind with
                    | NestedUpdated newKind -> finish newKind
                    | NestedMissingIndex(listField, count) ->
                        Error(missingListIndex targetNode.Kind target listField count)
                    | NestedIndexOutOfRange(listField, count, requested) ->
                        Error(nestedIndexOutOfRange targetNode.Kind target listField count requested)
                    | NestedFieldNotFound(failingSegment, availableAtSegment) ->
                        Error(nestedFieldNotFound targetNode.Kind target path failingSegment availableAtSegment)
                    | NestedNotSupported -> Error(pathNotSupportedYet targetNode.Kind target path)
                    | NestedTypeMismatch detail -> valueTypeMismatch detail)

    | TreeOp.ReplaceBinding(target, slot, binding) ->
        root
        |> rewriteNode target (fun targetNode ->
            match dispatchReplaceBinding slot binding targetNode.Kind with
            | Ok newKind ->
                let written = { targetNode with Kind = newKind }

                match
                    writtenMember
                        targetNode.Kind
                        [ { Field = canonicaliseField slot
                            Index = None } ]
                with
                | Some(at, _) ->
                    // The op's structured default is the slot's to read: what it could not read
                    // is carried, and what it read is the binding's own.
                    let brought =
                        carriedOfBinding binding (typedAt written at)
                        @ (keptUnder [ PathSegment.Key "binding" ] kept
                           |> List.filter (fun (p, _) -> p <> [ PathSegment.Key "defaultValue" ]))

                    Ok(rekeep at brought written)
                | None -> Ok written
            | Error err ->
                // Repair the slotNotFound id placeholder with the real target id.
                match err.Code with
                | ApplyErrorCode.SlotNotFound -> Error(slotNotFound targetNode.Kind target slot)
                | _ -> Error err)

    | TreeOp.UpdateStyle(target, style) ->
        // `Node.Style` is an option since the swap; `None` is the canonical
        // default form (the encoder omits the key on `None`, where a
        // `Some Defaults.style` would emit an empty `"style":{}`), so a
        // default-valued payload normalises to `None` here.
        let normalised =
            if style = Fuaran.UI.Defaults.style then
                None
            else
                Some style

        let brought = keptUnder [ PathSegment.Key "style" ] kept

        setNode target (fun n -> { n with Style = normalised } |> rekeep [ PathSegment.Key "style" ] brought) root

    | TreeOp.PatchStyle(target, delta) ->
        // Phase 2291 — a patch over the node's CURRENT style (an absent style is
        // the default record), with the same all-default normalisation as
        // `UpdateStyle`: the fields the delta names are set, the rest carried.
        let patch (n: Node<'Msg>) =
            let patched =
                StyleDelta.applyTo (n.Style |> Option.defaultValue Fuaran.UI.Defaults.style) delta

            { n with
                Style =
                    if patched = Fuaran.UI.Defaults.style then
                        None
                    else
                        Some patched }

        setNode target patch root

    | TreeOp.UpdateState(target, state) ->
        // Same normalisation as UpdateStyle — an all-`None` StateBehaviour is
        // the canonical `None` envelope slot.
        let normalised =
            if state.OnLoading.IsNone && state.OnEmpty.IsNone && state.OnError.IsNone then
                None
            else
                Some state

        let brought = keptUnder [ PathSegment.Key "state" ] kept

        setNode target (fun n -> { n with State = normalised } |> rekeep [ PathSegment.Key "state" ] brought) root

    | TreeOp.UpdateAccessibility(target, accessibility) ->
        // Phase 2527 — the same normalisation again: a record setting no field is
        // the absent trait, so an edit can remove one. Field by field, because a
        // `Binding` carries closures and has no equality.
        let empty =
            accessibility.Label.IsNone
            && accessibility.LabelledBy.IsNone
            && accessibility.DescribedBy.IsNone
            && accessibility.Role.IsNone
            && accessibility.Speak.IsNone
            && accessibility.LiveRegion.IsNone
            && accessibility.Hidden.IsNone

        let normalised = if empty then None else Some accessibility

        let brought = keptUnder [ PathSegment.Key "accessibility" ] kept

        setNode
            target
            (fun n ->
                { n with Accessibility = normalised }
                |> rekeep [ PathSegment.Key "accessibility" ] brought)
            root

    | TreeOp.UpdateTooltip(target, tooltip) ->
        let brought = keptUnder [ PathSegment.Key "tooltip" ] kept

        setNode target (fun n -> { n with Tooltip = tooltip } |> rekeep [ PathSegment.Key "tooltip" ] brought) root

    // The structural legs run through `Fuaran.Core.Ops` (Phase 379). See the
    // Core.Ops delegation block above for the witnesses + rejection mapping.
    | TreeOp.InsertChild(parentId, child) -> applyStructural (StructuralOp.InsertChild(parentId, child)) root
    | TreeOp.RemoveNode target -> applyStructural (StructuralOp.RemoveNode target) root
    | TreeOp.MoveNode(target, newParentId) -> applyStructural (StructuralOp.MoveNode(target, newParentId)) root
    | TreeOp.ReorderChildren(parentId, newOrder) ->
        applyStructural (StructuralOp.ReorderChildren(parentId, newOrder)) root

    | TreeOp.ReplaceRoot node ->
        // The whole-tree swap: the only op that legally changes the root node id.
        Ok node

    | TreeOp.Batch inner ->
        let rec loop idx state remaining =
            match remaining with
            | [] -> Ok state
            | next :: rest ->
                match applyOne (keptUnder [ PathSegment.Key "ops"; PathSegment.Index idx ] kept) next state with
                | Ok updated -> loop (idx + 1) updated rest
                | Error err ->
                    Error
                        { err with
                            Code = ApplyErrorCode.BatchAborted idx
                            Message = sprintf "Batch aborted at inner op #%d: %s" idx err.Message }

        match loop 0 root inner with
        | Ok updated -> Ok updated
        | Error err ->
            // All-or-nothing: do NOT return any partial state. Caller's
            // original `root` reference is unchanged; the Error path returns
            // the structured failure so the AI can recover.
            Error err

// ─── Apply-time §21 limits ─────────────────────────────────────────────────
//
// The decoder bounds what ARRIVES; nothing bounded what an apply PRODUCES. A
// tree assembled op by op — a `Progressive` stream of small frames, a replay, a
// driven session — grows past `WireLimits.MaxDepth` or `MaxNodes` without any
// single op looking unusual, and the result is a tree this host holds happily
// and no host can decode, including this one on the next round trip.
//
// Checking here is what makes the refusal ATTRIBUTABLE. The pre-emit validator
// already reports `MaxDepthExceeded`, but it walks a finished tree and names
// whichever node it reached — a node that is not at fault, in an operation long
// since finished. As an apply outcome the failure names the op that crossed the
// line, at the moment it crossed it, and travels to the op-stream and telemetry
// sinks by the same route as every other `ApplyError` (FGP 5): the op-stream
// witness's `Apply` IS this function, and `Streaming.applyFold` folds through it,
// so the `Progressive` path is covered by the same guard rather than a second one.

/// A tree's height in levels (the root alone is 1) and its node count — the
/// two figures `WireLimits.MaxDepth` / `MaxNodes` bound.
type private TreeMetrics = { Depth: int; Count: int }

/// The tree's depth and node count in ONE walk — two walks would pay twice for
/// the same traversal.
///
/// Over `Introspect.descendantNodes`, deliberately, rather than the structural
/// `getChildren`: a node held in a `Switch` case, an `ErrorBoundary` slot or a
/// `State` alternative is a node the decoder counts and this bound must too.
/// `descendantNodes` is the same surface the §4g duplicate-id refusal walks
/// (Core's keyed engine, through `Introspect.keyedWitness`), for the same reason.
/// Fuaran.Core.Tree has no height combinator to delegate this to.
let rec private measure (node: Node<'Msg>) : TreeMetrics =
    Introspect.descendantNodes node
    |> List.fold
        (fun acc child ->
            let below = measure child

            { Depth = max acc.Depth (below.Depth + 1)
              Count = acc.Count + below.Count })
        { Depth = 1; Count = 1 }

// ─── Incremental limits (Phase 2060) ───────────────────────────────────────
//
// `measure` over the whole result after every insert made a progressive build
// pay a walk of the tree per node. A tree's metrics are a property of the
// (immutable) value, so they are remembered beside it, by reference, for as
// long as the tree is alive: an `InsertChild` against a tree whose metrics are
// known derives the result's from the inserted subtree's size and the resolved
// parent's depth — exact, because an insert only adds — and the ops that cannot
// change a node (field edits, a reorder) carry them across unchanged. Every
// other op, and a tree met for the first time, is measured whole, so the
// figures a refusal quotes are the ones the full walk would give.
//
// The ops that ALSO take nodes out — `EditNode` and `UpdateState` replace what
// they hold, `MoveNode` relocates, a `Batch` composes — stay on the result
// walk: an upper bound from what they put in cannot say exactly what is left,
// and a bound that refused what the walk admits would be a new refusal.
//
// .NET keeps the record in a `ConditionalWeakTable`, keyed by the tree's
// identity and dropped with it; a Fable build keeps none and measures every
// time, which is what both builds did before.

#if FABLE_COMPILER
let private recall (_: Node<'Msg>) : TreeMetrics option = None

let private remember (_: Node<'Msg>) (_: TreeMetrics) : unit = ()
#else
let private known =
    System.Runtime.CompilerServices.ConditionalWeakTable<obj, TreeMetrics>()

let private recall (tree: Node<'Msg>) : TreeMetrics option =
    match known.TryGetValue(box tree) with
    | true, metrics -> Some metrics
    | _ -> None

let private remember (tree: Node<'Msg>) (metrics: TreeMetrics) : unit = known.AddOrUpdate(box tree, metrics)
#endif

/// The metrics of `updated`, the tree `op` made of `root` — from `root`'s and
/// the inserted subtree's where the op only adds, by a walk otherwise.
let private metricsAfter (op: TreeOp<'Msg>) (root: Node<'Msg>) (updated: Node<'Msg>) : TreeMetrics =
    match op with
    | TreeOp.ReplaceRoot node -> measure node
    | TreeOp.InsertChild(parentId, child) ->
        match recall root, Introspect.depthOf parentId root with
        | Some before, Some parentDepth ->
            let added = measure child

            { Depth = max before.Depth (parentDepth + 1 + added.Depth)
              Count = before.Count + added.Count }
        | _ -> measure updated
    | _ -> measure updated

/// True when `op` leaves every node where it was and adds none, so the result's
/// metrics are `root`'s.
let rec private keepsShape (op: TreeOp<'Msg>) : bool =
    match op with
    | TreeOp.UpdateProp _
    | TreeOp.ReplaceBinding _
    | TreeOp.UpdateStyle _
    | TreeOp.PatchStyle _
    | TreeOp.UpdateAccessibility _
    | TreeOp.UpdateTooltip _
    | TreeOp.ReorderChildren _ -> true
    | TreeOp.Batch inner -> inner |> List.forall keepsShape
    | _ -> false

/// True when an op can increase the tree's depth or node count, and therefore
/// when its result needs checking.
///
/// DERIVED FROM WHAT THE OP PUTS IN (Phase 2141), not from a hand list. An op
/// whose `TreeOp.inserted` is non-empty carries nodes into the tree and is
/// checked: `InsertChild`, `ReplaceRoot`, an `EditNode` whose new kind holds
/// children, an `UpdateState` attaching `onLoading` / `onEmpty`. The hand list
/// this replaces named only the first two, and said the last two "rewrite a
/// node in place" - they put whole subtrees in, and a stream of them grew a
/// tree past both limits unchecked. The derivation reads NODES rather than
/// ids, because a payload whose ids repeat has fewer ids than nodes.
///
/// `MoveNode` puts nothing in, so the count cannot change - but it IS checked,
/// for depth. Relocating a subtree under a deep leaf stacks two depths that
/// each passed: a root over two branches each half the limit deep is legal,
/// and moving one branch under the other's leaf nests past `MaxDepth`. Depth is
/// a property of placement, not of how many nodes there are.
///
/// Everything else is exempt, because it cannot grow the tree: `UpdateProp`,
/// `ReplaceBinding`, `UpdateStyle` and `PatchStyle` carry no node (`UpdateProp` refuses every
/// node-valued field - children, an `ErrorBoundary`'s arms, a `Switch`'s cases),
/// `RemoveNode` shrinks, and `ReorderChildren` permutes children in place.
let rec private opCanGrow (op: TreeOp<'Msg>) : bool =
    match op with
    | TreeOp.MoveNode _ -> true
    | TreeOp.Batch inner -> inner |> List.exists opCanGrow
    | _ -> not (List.isEmpty (Fuaran.UI.Ops.TreeOp.inserted op))

/// Refuse a result breaching `WireLimits.MaxDepth` / `MaxNodes`. Judged on the
/// RESULT's figures, because the op alone determines neither: the same
/// `InsertChild` is fine under a shallow parent and over the line under a deep
/// one. The figures are `metricsAfter`'s — incremental where the op only adds.
let private checkTreeLimits (metrics: TreeMetrics) (tree: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    if metrics.Depth > Fuaran.UI.WireLimits.MaxDepth then
        Error(
            limitExceeded (
                sprintf
                    "Applying this op would nest nodes %d levels deep, past the wire limit MaxDepth = %d (WIRE_FORMAT §21)."
                    metrics.Depth
                    Fuaran.UI.WireLimits.MaxDepth
            )
        )
    elif metrics.Count > Fuaran.UI.WireLimits.MaxNodes then
        Error(
            limitExceeded (
                sprintf
                    "Applying this op would produce a tree of %d nodes, past the wire limit MaxNodes = %d (WIRE_FORMAT §21)."
                    metrics.Count
                    Fuaran.UI.WireLimits.MaxNodes
            )
        )
    else
        Ok tree

// ─── Apply-time id uniqueness (WIRE_FORMAT §8.1) ───────────────────────────
//
// Every op addresses its target by NodeId alone, so a tree that holds one id
// twice makes every later id-addressed op ambiguous. The decoder judges shape
// and accepts a repeated id; the pre-emit validator sees one only on a finished
// tree, after an apply has already built it. And an apply COULD build one from
// parts that each decoded cleanly: a `ReplaceRoot` whose payload repeats an id,
// an `EditNode` or `UpdateState` whose new nodes collide with the rest of the
// tree (Phase 2172). `InsertChild` is refused through Core's keyed engine,
// which checks the graft against the whole tree before it is made, so what an
// insert installs is never charged again here (Phase 2060: that second walk of
// the result was one of a progressive build's per-node whole-tree walks).
//
// The check reads the RESULT and charges the op only for ids IT installed
// (`TreeOp.inserted`, through every keyed position): an installed id the result
// holds more than once is refused with `DuplicateNodeId`. Reading the result is
// what lets an `EditNode` restate the children it replaces, and an
// `UpdateState` replace an alternative with one of the same id - the old node
// leaves as the new one arrives. A duplicate already present before the op is
// not the op's: the decoder admits such a tree, and refusing every later edit
// to it would strand a document the op did not break.
//
// Cost: one walk of the result to count ids, plus one walk of the installed
// subtrees, paid only by an op that installs nodes other than by an insert.
// This host keeps no id index, so the rest of the tree has to be walked to know
// what an installed id could collide with.

/// The nodes `op` installs that Core's insert check has not already judged:
/// everything `TreeOp.inserted` names except an `InsertChild`'s child.
let rec private uncheckedInstalls (op: TreeOp<'Msg>) : Node<'Msg> list =
    match op with
    | TreeOp.InsertChild _ -> []
    | TreeOp.Batch inner -> inner |> List.collect uncheckedInstalls
    | _ -> Fuaran.UI.Ops.TreeOp.inserted op

/// The first id an op installed that `tree` holds more than once — counted over
/// Core's keyed walk (`Introspect.allNodeIds`).
let private firstInstalledDuplicate (installed: Node<'Msg> list) (tree: Node<'Msg>) : NodeId option =
    let counts = Dictionary<NodeId, int>()

    for id in allNodeIds tree do
        match counts.TryGetValue id with
        | true, n -> counts[id] <- n + 1
        | _ -> counts[id] <- 1

    installed
    |> List.tryPick (fun node ->
        allNodeIds node
        |> List.tryFind (fun id ->
            match counts.TryGetValue id with
            | true, n -> n > 1
            | _ -> false))

/// Refuse a result in which an id the op installed is held twice. Runs after
/// the limits guard, so an op breaching both reports `LimitExceeded`.
let private checkInstalledIds (op: TreeOp<'Msg>) (tree: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    match uncheckedInstalls op with
    | [] -> Ok tree
    | installed ->
        match firstInstalledDuplicate installed tree with
        | Some nodeId -> Error(duplicateNodeId nodeId)
        | None -> Ok tree

// ─── Public entry ──────────────────────────────────────────────────────────

/// One op with its kept-member slot, then the §21 limits and the installed-id check.
let private applyWith (kept: Kept) (op: TreeOp<'Msg>) (root: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    match applyOne kept op root with
    | Error err -> Error err
    | Ok updated ->
        let limited =
            if opCanGrow op then
                let metrics = metricsAfter op root updated
                remember updated metrics
                checkTreeLimits metrics updated
            else
                if keepsShape op then
                    recall root |> Option.iter (remember updated)

                Ok updated

        limited |> Result.bind (checkInstalledIds op)

/// Apply a single tree-op against `root`, returning either the updated tree
/// or a structured §4d AI-recovery error. Callers fold this themselves to
/// apply an ordered op list; for atomic application of multiple ops, wrap
/// in `TreeOp.Batch`.
///
/// The result of an op that can grow the tree is checked against the §21
/// limits (`LimitExceeded`), then the result of an op that installs nodes is
/// checked for an installed id held twice (`DuplicateNodeId`, §8.1). A `Batch`
/// is checked once, on the tree it produces.
///
/// A node's kept members (WIRE_FORMAT §15.8) move as §15.8 rules: the entries under a
/// member the op writes go, and `EditNode` drops the kind's; an op an author built brings
/// none (`applyKept` applies a decoded op with the ones it brings).
let apply (op: TreeOp<'Msg>) (root: Node<'Msg>) : Result<Node<'Msg>, ApplyError> = applyWith [] op root

/// `apply` for a decoded op with its kept-member slot (`JsonDecode.decodeOpKept`, Phase
/// 2880): the op's value brings the kept members its bytes carried, so an `EditNode`
/// installs its new kind's, and an `UpdateAccessibility`, `UpdateState`, `UpdateStyle`,
/// `UpdateTooltip` or `ReplaceBinding` the ones of the record or case it writes.
let applyKept (op: KeptOp<'Msg>) (root: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    applyWith (Fuaran.UI.HostPrelude.KeptMembers.entries op.KeptMembers) op.Op root
