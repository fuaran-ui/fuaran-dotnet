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

// ─── The binding type check (Phase 2683) ───────────────────────────────────

/// What a binding slot holds, decided by an explicit test rather than a caught cast, so a value of
/// the wrong type is refused alike on both pipelines. Until Phase 2683 the refusal was the
/// `InvalidCastException` `unbox` raises on .NET; under Fable `unbox` is a no-op that raises
/// nothing, so the same op was admitted there carrying, say, a string in a float slot.
///
/// - `Holds` tests that an in-process value already IS the slot's type, and takes it as it is.
/// - `Read` is the slot's own decode rule (§3.4) over the shapes the wire decoder produces (a
///   decoded integer arrives as a float, a list as an `obj list`, an object as a `Map`).
/// - `Defer` is how a value a binding produces at RESOLUTION is taken (a `Query` accessor's result,
///   a `Computed` value, a `Local` parse): that runs at render, not at apply, so it has no refusal
///   to give here and keeps the cast it always had.
type private SlotType<'T> =
    { Name: string
      Holds: obj -> 'T option
      Read: obj -> 'T option
      Defer: obj -> 'T }

module private SlotType =
    /// The decode rule only: every in-process value of the type is one the rule reads.
    let viaRule (name: string) (read: obj -> 'T option) : SlotType<'T> =
        { Name = name
          Holds = fun _ -> None
          Read = read
          Defer = unbox<'T> }

    let ofFloat: SlotType<float> =
        { viaRule "float" JsonDecode.Coerce.defaultFloat with
            Holds =
                function
                | :? float as f -> Some f
                | _ -> None }

    /// An integer the rule does not read (a fraction) is no int, so no in-process test is needed;
    /// under Fable a type test against `int` would also admit every JavaScript number.
    let ofInt: SlotType<int> = viaRule "int" JsonDecode.Coerce.defaultInt

    let ofBool: SlotType<bool> =
        { viaRule "bool" JsonDecode.Coerce.defaultBool with
            Holds =
                function
                | :? bool as b -> Some b
                | _ -> None }

    let ofString: SlotType<string> =
        { viaRule "string" JsonDecode.Coerce.defaultString with
            Holds =
                function
                | :? string as s -> Some s
                | _ -> None }

#if FABLE_COMPILER
    /// Fable refuses a type test against a generic type, so an F# list and a row are told by their
    /// JavaScript constructor, as the decoder's own `objToJson` tells them (Phase 191).
    let private emptyList: obj = box ([]: obj list)

    let private isList (v: obj) : bool = JsonDecode.Coerce.sameCtor v emptyList

    let private isRow (v: obj) : bool =
        JsonDecode.Coerce.sameCtor v JsonDecode.Coerce.emptyStringMap
#endif

    /// An in-process F# list of the slot's element type: on .NET the list's own type; under Fable,
    /// whose type test cannot see a generic argument, the list and then each element.
    let private listOf<'E> (isElement: obj -> bool) (v: obj) : 'E list option =
#if FABLE_COMPILER
        if isList v && List.forall isElement (unbox<obj list> v) then
            Some(unbox<'E list> v)
        else
            None
#else
        ignore isElement

        match v with
        | :? ('E list) as items -> Some items
        | _ -> None
#endif

    let ofFloatList: SlotType<float list> =
        { viaRule "float list" JsonDecode.Coerce.defaultFloatList with
            Holds = listOf<float> (fun e -> e :? float) }

    let ofStringList: SlotType<string list> =
        { viaRule "string list" JsonDecode.Coerce.defaultStringList with
            Holds = listOf<string> (fun e -> e :? string) }

    let ofSelectOptions: SlotType<SelectOption list> =
        { viaRule "SelectOption list" JsonDecode.Coerce.defaultSelectOptions with
            Holds = listOf<SelectOption> (fun e -> e :? SelectOption) }

    let ofMarkers: SlotType<MapMarker list> =
        { viaRule "MapMarker list" JsonDecode.Coerce.defaultMarkers with
            Holds = listOf<MapMarker> (fun e -> e :? MapMarker) }

    /// fuaran#665 — a rows payload is a sequence of rows: the decoder's `obj list` of `Map`s, or a
    /// host's own `Row seq`. Taken EAGERLY, so a value that is not one is refused here rather than
    /// at first enumeration during render. A single row, or a string, is not a row sequence.
    let private rowSeq (v: obj) : Row seq option =
#if FABLE_COMPILER
        match v with
        | null
        | :? string -> None
        | _ when isRow v -> None
        | :? System.Collections.IEnumerable as items ->
            let all = [ for item in items -> item ]

            if List.forall isRow all then
                Some(all |> List.map unbox<Row> |> Seq.ofList)
            else
                None
        | _ -> None
#else
        match v with
        | :? System.Collections.Generic.IEnumerable<obj> as items ->
            let all = Seq.toList items

            if all |> List.forall (fun item -> item :? Row) then
                Some(all |> List.map (fun item -> item :?> Row) |> Seq.ofList)
            else
                None
        | _ -> None
#endif

    let ofRows: SlotType<Row seq> =
        { Name = "Row seq"
          Holds = rowSeq
          Read = JsonDecode.Coerce.defaultRows
          // A rows accessor's result is taken element-wise, as it always was.
          Defer = fun v -> unbox<obj seq> v |> Seq.toList |> List.map unbox<Row> |> Seq.ofList }

    /// A default (or a `Static` value) as the slot takes it: an in-process value of the type as it
    /// is, else the one the slot's decode rule reads from it (Phase 2926, 2955).
    let value (slot: SlotType<'T>) (v: obj) : 'T option =
        match slot.Holds v with
        | Some t -> Some t
        | None -> slot.Read v

    /// A `Static` value the slot cannot take is the op's refusal (Phase 2943), and so is a `Static`
    /// holding `null`, or no value, at every slot (Phase 2956, D60).
    let staticValue (slot: SlotType<'T>) (v: obj) : Result<'T, string> =
        match value slot v with
        | Some t -> Ok t
        | None when isNull v -> Error "a Static holding null is not a value of the slot's type"
        | None -> Error("a Static value that is not of type " + slot.Name)

/// Reshape a `Binding<obj>` (the wire-shape `ReplaceBinding` carries) into the slot's typed
/// `Binding<'T>`. A default the slot cannot take is no default here, and `applyOne` carries it as
/// written (§5, Phase 2926); a `Static` value it cannot take is the op's refusal.
let rec private mapBinding<'T> (slot: SlotType<'T>) (b: Binding<obj>) : Result<Binding<'T>, string> =
    let conv = slot.Defer
    let readDefault = SlotType.value slot

    match b with
    | Binding.Static None -> Ok(Binding.Static None)
    | Binding.Static(Some v) -> SlotType.staticValue slot v |> Result.map (Some >> Binding.Static)
    | Binding.Query(name, accessor, dependsOn) -> Ok(Binding.Query(name, accessor >> conv, dependsOn))
    | Binding.Filter(name, dv) -> Ok(Binding.Filter(name, dv |> Option.bind readDefault))
    | Binding.Selection(id, accessor, dv, fld) ->
        Ok(Binding.Selection(id, accessor >> conv, dv |> Option.bind readDefault, fld))
    | Binding.State(key, defaultValue) -> Ok(Binding.State(key, defaultValue |> Option.bind readDefault))
    | Binding.Computed f -> Ok(Binding.Computed(f >> conv))
    // Phase 765 — the host furnishes the instant; the accessor composes like
    // any other obj-erased source.
    | Binding.Now(accessor, grain) -> Ok(Binding.Now(accessor >> conv, grain))
    // i18n bindings carry only string key + JVal-typed args, no
    // 'T payload to cast. Pass through; the resolver enforces 'T = string at
    // resolution time.
    | Binding.I18n(key, args) -> Ok(Binding.I18n(key, args))
    // Local bindings carry an initialFrom of the same 'T plus
    // obj-erased onCommit / format / parse. Recurse initialFrom; box-wrap
    // 'T → obj on the obj-typed projections so the typed payload matches.
    // Fuaran-UI Phase 1538 — `codec` and `commitTo` are WIRE data, not closures,
    // so they carry across the erasure untouched: a cast that dropped them would
    // silently turn a declared buffer back into an inert one.
    | Binding.Local(flushOn, format, initialFrom, onCommit, parse, codec, commitTo) ->
        mapBinding slot initialFrom
        |> Result.map (fun initial ->
            Binding.Local(
                flushOn,
                (fun (t: 'T) -> format (box t)),
                initial,
                onCommit |> Option.map (fun oc -> fun (t: 'T) -> oc (box t)),
                (fun s -> parse s |> Result.map conv),
                codec,
                commitTo
            ))
    // Format bindings carry a `Binding<float>` source + bounded
    // Format / LocaleSource — no 'T payload to cast (the formatter always
    // produces a string). Pass through; the resolver enforces 'T = string
    // at resolution time (same posture as `Binding.I18n`).
    | Binding.Format(source, format, locale) -> Ok(Binding.Format(source, format, locale))
    // Transform bindings carry a `Fuaran.Core` source + pipeline (no 'T payload — the rows are
    // produced obj-boxed by the evaluator). Pass through; the resolver evaluates it at resolution
    // time (same posture as `Binding.Format` / `Binding.I18n`).
    // `parameters` are `Binding<obj>` sources (no outer 'T payload — like I18n args), so they pass
    // through unchanged alongside the source + pipeline.
    | Binding.Transform(source, pipeline, parameters) -> Ok(Binding.Transform(source, pipeline, parameters))
    // Fuaran-UI Phase 1534 — the expression yields a CELL, boxed by the evaluator,
    // so there is no 'T payload to cast here either. Pass through; the resolver
    // evaluates it at resolution time (the `Binding.Transform` posture above).
    | Binding.Expr(expr, parameters) -> Ok(Binding.Expr(expr, parameters))
    // Invoke bindings carry a capability id + scalar args (no 'T payload — the resolved value is a
    // host-produced `Deferred`). Pass through; the resolver dispatches at resolution time.
    | Binding.Invoke(capabilityId, args) -> Ok(Binding.Invoke(capabilityId, args))

/// What a binding slot is written with: the binding a `ReplaceBinding` carries, or the value an
/// `UpdateProp` writes at a binding-typed member, which applies as the `ReplaceBinding` naming the
/// member as its slot (§3.4, Phase 2966).
[<RequireQualifiedAccess>]
type private SlotValue =
    /// A `Binding<obj>`: the op's own, or an `UpdateProp` value read by the wire's binding rule.
    | Carried of Binding<obj>
    /// An `UpdateProp`'s in-process value no wire rule reads: written as it is when it is a binding
    /// of the slot's type, else the op's `KindMismatch`. Never built under Fable.
    | Native of obj

/// The slot's typed binding, or why the value is not one.
let private slotBinding<'T> (slot: SlotType<'T>) (value: SlotValue) : Result<Binding<'T>, string> =
    match value with
    | SlotValue.Carried b -> mapBinding slot b
#if FABLE_COMPILER
    | SlotValue.Native _ -> Error("a value that is not a binding of type " + slot.Name)
#else
    | SlotValue.Native v ->
        match v with
        | :? Binding<'T> as typed -> Ok typed
        | _ -> Error("a value that is not a binding of type " + slot.Name)
#endif

// ─── UpdateProp dispatch — per spec-record top-level fields ────────────────
//
// Each dispatch returns `Result<NodeKind<'Msg>, string>` — `Error msg` is
// caught above and folded into `fieldNotFound` / `kindMismatch` /
// `pathNotSupportedYet` as appropriate. The `PropValue` payload is lowered to
// a single `obj` representation at the `applyOne` entry (see
// `PropValue.toObj`): a `Wire` lowers its `JVal` to the structural shapes the
// `JsonDecode.Coerce.*` decoders parse; a `Native` carries an in-process value,
// which `coerceField` reads by the same decoder and takes as it is only when it
// is no wire shape.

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
    /// The `ReplaceBinding` a binding-typed member applies as refused, with its own error (Phase 2966).
    | Refused of ApplyError

/// An in-process value the field's type holds, taken as it is; under Fable, whose `unbox` checks
/// nothing and whose type test cannot name a generic argument, it is taken unchecked.
let private inProcess<'T> (why: string) (v: obj) : Result<'T, string> =
#if FABLE_COMPILER
    ignore why
    Ok(unbox<'T> v)
#else
    match v with
    | :? 'T as t -> Ok t
    | _ -> Error why
#endif

/// Coerce the boxed `obj` carried by an `UpdateProp` value into the field's typed `'T`, by one
/// path on both pipelines (Phase 2683): the field's decoder, named at the call site, reads the
/// value first; a value it refuses that is no wire shape at all (a `Native` F# value, say a bound
/// `TextSource` or a `CellFormat`, as `TreeOpDiff` emits) is taken as the in-process value it is.
/// A wire-shaped value the decoder refuses keeps the decoder's refusal, whose message names the
/// shape it wanted rather than a CLR cast string.
///
/// The decoder is named at the call site rather than dispatched on `typeof<'T>`, which Fable
/// erases (Phase 191). Until Phase 2683 .NET tried `unbox` first and the decoder only on an
/// `InvalidCastException`, while Fable ran the decoder alone and refused every in-process value
/// it could not read, so the diff's field-level edit verified on .NET and fell to `EditNode` in
/// the browser.
///
/// The coercer refuses with its typed `DecodeError` (Phase 2065); the apply
/// engine keeps only its `Message`, because the `KindMismatch` it re-frames into
/// is an `ApplyError` whose §4d envelope has no slot for a decode code.
let private limitPrefix = "LIMIT_EXCEEDED:"

let private coerceField (coerce: obj -> Result<'T, JsonDecode.DecodeError>) (v: obj) : Result<'T, string> =
    match coerce v with
    | Ok t -> Ok t
    | Error e when
        e.Code = JsonDecode.DecodeErrorCode.toString JsonDecode.DecodeErrorCode.LIMIT_EXCEEDED
        && JsonDecode.Coerce.readsAsWire v
        ->
        Error(limitPrefix + e.Message)
    | Error e when JsonDecode.Coerce.readsAsWire v -> Error e.Message
    | Error e -> inProcess<'T> e.Message v

/// The generated reach table's typed writes read their value through `coerceField` too (Phase 2965).
let private reader: UpdatePropReach.IRead =
    { new UpdatePropReach.IRead with
        member _.Read<'T>(read: obj -> Result<'T, JsonDecode.DecodeError>, value: obj) = coerceField read value }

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
    | "Format" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryCellFormat v
            |> Result.map (fun x -> { spec with Format = x }))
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
    | _ -> UnknownField

let private updateLink (field: string) (v: obj) (spec: LinkSpec) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Link(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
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
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Label = x }))
    | _ -> UnknownField

let private updateCallout (field: string) (v: obj) (spec: CalloutSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Callout(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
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
    | _ -> UnknownField

let private updateSplitPanel (field: string) (v: obj) (spec: SplitPanelSpec<'Msg>) : UpdateResult<'Msg> =
    match field with
    | "Weight" ->
        match coerceField JsonDecode.Coerce.tryFloat v with
        | Ok x -> Updated(NodeKind.SplitPanel({ spec with Weight = x }))
        | Error msg -> TypeMismatch msg
    | _ -> UnknownField

let private updateTabs (field: string) (v: obj) (spec: TabsSpec<'Msg>) : UpdateResult<'Msg> =
    match field with
    | "Orientation" ->
        match coerceField JsonDecode.Coerce.tryOrientation v with
        | Ok x -> Updated(NodeKind.Tabs({ spec with Orientation = x }))
        | Error msg -> TypeMismatch msg
    | _ -> UnknownField

let private updateSummaryList (field: string) (v: obj) (spec: SummaryListSpec<'Msg>) : UpdateResult<'Msg> =
    // SummaryList carries an optional section heading + a Children
    // list. Children holds nodes, so the reach table refuses it before
    // this dispatch, as at every other layout.
    match field with
    | "Heading" ->
        match coerceField JsonDecode.Coerce.tryTextSourceOption v with
        | Ok x -> Updated(NodeKind.SummaryList({ spec with Heading = x }))
        | Error msg -> TypeMismatch msg
    | _ -> UnknownField

let private updateDisclosure (field: string) (v: obj) (spec: DisclosureSpec<'Msg>) : UpdateResult<'Msg> =
    // Disclosure carries Heading (required) + Open binding +
    // DefaultOpen bool + Children list. OnToggle is a closure and Children
    // holds nodes: the reach table refuses both before this dispatch.
    match field with
    | "Heading" ->
        match coerceField JsonDecode.Coerce.tryTextSource v with
        | Ok x -> Updated(NodeKind.Disclosure({ spec with Heading = x }))
        | Error msg -> TypeMismatch msg
    | "DefaultOpen" ->
        match coerceField JsonDecode.Coerce.tryBool v with
        | Ok x -> Updated(NodeKind.Disclosure({ spec with DefaultOpen = x }))
        | Error msg -> TypeMismatch msg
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
    | "Format" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryCellFormat v
            |> Result.map (fun x -> { spec with Format = x }))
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
// already uses, and it is why neither handler nor binding fields are wired here:
//
//   * UpdateProp      — literal, field-shaped values (a label, a variant, a
//                       flag, an accept list).
//   * ReplaceBinding  — `Binding<_>` slots (`Select.Source` / `Select.Value`,
//                       and every kind's optional `Disabled`), which is what
//                       `Introspect.bindingSlots` enumerates them for. An
//                       `UpdateProp` at one applies as that `ReplaceBinding`
//                       before this dispatch (Phase 2966).
//   * EditNode        — closure-typed fields (`OnChange`, `OnSelect`), which
//                       are not expressible as a wire value at all. An
//                       `Action<_>` member (`OnClick`, `OnSubmit`) is a wire
//                       value, written by the generated table (Phase 2968, D57).
//
// A closure-bearing field therefore reports `NotSupportedYet` (which names the
// right op in its remediation) rather than `UnknownField` (which would claim the
// field does not exist).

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
    | "Icon" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryStringOption v
            |> Result.map (fun x -> { spec with Icon = x }))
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
// The division of labour is unchanged: a `Binding` slot is written by the
// `ReplaceBinding` an `UpdateProp` there applies as (Phase 2966), and closure-typed
// handlers and child subtrees stay `EditNode`'s and the structural ops', which
// report `NotSupportedYet` so the refusal names the right op rather than denying
// the field exists.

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
    | _ -> UnknownField

/// Phase 1111 — the `Embed` field surface. `Title` is an ordinary coercible
/// `TextSource` and takes `MediaSpec.Label`'s shape exactly. `Src` is a
/// `Binding` with no coercion from an untyped `obj`, the `ImageSpec.Src`
/// disposition. `AspectRatio` and `Permissions` are written by the generated
/// reach table (Phase 2965, D56), each read by its member's own decode rule, so
/// a permission token the decoder does not know is refused, never widened.
let private updateEmbed (field: string) (v: obj) (spec: EmbedSpec) : UpdateResult<'Msg> =
    match field with
    | "Title" ->
        match coerceField JsonDecode.Coerce.tryTextSource v with
        | Ok x -> Updated(NodeKind.Embed { spec with Title = x })
        | Error msg -> TypeMismatch msg
    | _ -> UnknownField

/// Phase 1076 — the `Media` field surface. `Label`, `Controls` and `Loop` are
/// ordinary coercible scalars and take the shapes `ImageSpec.Alt` /
/// `CodeBlockSpec.Copyable` already established. `Src` is named rather than left
/// to fall through: a `Binding` with no coercion from an untyped `obj`, exactly
/// as `ImageSpec.Src` is. `Kind` and `Tracks` are written by the generated reach
/// table (Phase 2967, D56), each read by the Media decoder's own reader.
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
    | "Dismissable" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryBool v
            |> Result.map (fun x -> { spec with Dismissable = x }))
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
    // `Children` is the structural ops' surface, refused by the reach table.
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
            |> Result.bind (fun x ->
                if
                    spec.ParentKeyField.IsSome
                    && (x |> Option.forall System.String.IsNullOrWhiteSpace || x = spec.ParentKeyField)
                then
                    Error
                        "DataGrid with 'parentKeyField' requires a non-empty 'rowKeyField' distinct from 'parentKeyField'"
                else
                    Ok { spec with RowKeyField = x }))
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
    | _ -> UnknownField

let private updateToggle (field: string) (v: obj) (spec: ToggleSpec<'Msg>) : UpdateResult<'Msg> =
    let wrap f =
        match f v with
        | Ok newSpec -> Updated(NodeKind.Toggle(newSpec))
        | Error msg -> TypeMismatch msg

    match field with
    | "Label" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryTextSource v
            |> Result.map (fun x -> { spec with Label = x }))
    | "Appearance" ->
        wrap (fun v ->
            coerceField JsonDecode.Coerce.tryToggleAppearance v
            |> Result.map (fun x -> { spec with Appearance = x }))
    | _ -> UnknownField

let private dispatchUpdateField (field: string) (v: obj) (kind: NodeKind<'Msg>) : UpdateResult<'Msg> =
    match kind with
    // -- Layout --
    | NodeKind.Box spec -> updateBox field v spec
    | NodeKind.SplitPanel spec -> updateSplitPanel field v spec
    | NodeKind.Tabs spec -> updateTabs field v spec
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
    | NodeKind.Toast spec -> updateToast field v spec
    // The old justification here claimed the spec is "mostly literal
    // strings, not the bound surface UpdateProp targets". That had it
    // backwards: literal strings are exactly what UpdateProp sets
    // (`Markdown.Text`, `Heading.Text`), and "change the code in this
    // block" is an obvious edit. Wired.
    | NodeKind.CodeBlock spec -> updateCodeBlock field v spec
    | NodeKind.Math spec -> updateMath field v spec
    // -- Input --
    | NodeKind.Button spec -> updateButton field v spec
    | NodeKind.Select spec -> updateSelect field v spec
    | NodeKind.Toggle spec -> updateToggle field v spec
    | NodeKind.FileUpload spec -> updateFileUpload field v spec
    | NodeKind.Form spec -> updateForm field v spec
    // -- Visualisation --
    | NodeKind.Chart spec -> updateChartTop field v spec
    | NodeKind.DataGrid spec -> updateGridTop field v spec
    | NodeKind.Map spec -> updateMapTop field v spec
    | NodeKind.FragmentDecl spec -> updateFragmentDecl field v spec
    | NodeKind.FragmentRef spec -> updateFragmentRef field v spec
    // No hand arm (Phase 2965): each member of these an `UpdateProp` reaches is written by the
    // generated table (`UpdatePropReach.write`) or by none yet, and the table classifies every
    // other name (`applyOne`). A node-holding member (ErrorBoundary's `Child`, Switch's `Cases`)
    // is swapped with EditNode.
    | NodeKind.Stepper _
    | NodeKind.Sparkline _
    | NodeKind.Tree _
    | NodeKind.Drawing _
    | NodeKind.Divider _
    | NodeKind.Filters _
    | NodeKind.Custom _
    | NodeKind.ErrorBoundary _
    | NodeKind.Switch _
    | NodeKind.Mount _ -> UnknownField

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
        // Phase 2965: the row property the column shows (§3.4's nested leg).
        | "Field" ->
            match coerceField JsonDecode.Coerce.tryStringOption v with
            | Ok x -> NestedUpdated(rebuild { col with Field = x })
            | Error msg -> NestedTypeMismatch msg
        // Value / Kind are closure-bearing — never addressable.
        | "Value"
        | "Kind" -> NestedNotSupported
        | _ -> NestedFieldNotFound(leaf, [ "Label"; "Format"; "Width"; "Field" ])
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
//
// A kind's slots are exactly its binding-typed fields (WIRE_FORMAT §3.4,
// Phase 2942), each named by its PascalCase field name; any other name is
// SlotNotFound. Each arm takes the binding by the slot's own type test
// (Phase 2683) and decode rule (Phase 2926); an optional slot installs `Some`.

/// Writes a binding at `slot` through `write` (None: the kind has no such
/// slot), mapping a binding whose inner value the slot's type cannot hold to
/// KindMismatch naming the kind's slots.
let private replaceBindingIn
    (kind: NodeKind<'Msg>)
    (slots: string list)
    (slot: string)
    (write: string -> Result<NodeKind<'Msg>, string> option)
    : Result<NodeKind<'Msg>, ApplyError> =
    match write slot with
    | Some(Ok k) -> Ok k
    | Some(Error why) ->
        Error(
            kindMismatch
                (sprintf "Binding inner value does not match %s.%s expected type: %s" (kindName kind) slot why)
                { ApplyHint.empty with
                    NodeKind = Some(kindName kind)
                    AvailableFields = slots }
        )
    | None -> Error(slotNotFound kind (NodeId "_") slot)

let private dispatchReplaceBinding
    (slot: string)
    (b: SlotValue)
    (kind: NodeKind<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    /// The binding the slot's type takes, written by `write`.
    let take (slotType: SlotType<'T>) (write: Binding<'T> -> NodeKind<'Msg>) =
        Some(slotBinding slotType b |> Result.map write)

    let into slots write = replaceBindingIn kind slots slot write

    match kind with
    | NodeKind.Metric(spec) ->
        into [ "Value"; "Trend" ] (function
            | "Value" -> take SlotType.ofFloat (fun v -> NodeKind.Metric { spec with Value = v })
            | "Trend" -> take SlotType.ofFloat (fun v -> NodeKind.Metric { spec with Trend = Some v })
            | _ -> None)
    | NodeKind.Sparkline(spec) ->
        into [ "Source" ] (function
            | "Source" -> take SlotType.ofFloatList (fun v -> NodeKind.Sparkline { spec with Source = v })
            | _ -> None)
    | NodeKind.Progress(spec) ->
        into [ "Fraction" ] (function
            | "Fraction" -> take SlotType.ofFloat (fun v -> NodeKind.Progress { spec with Fraction = v })
            | _ -> None)
    | NodeKind.LabelValueRow(spec) ->
        into [ "Value" ] (function
            | "Value" -> take SlotType.ofFloat (fun v -> NodeKind.LabelValueRow { spec with Value = v })
            | _ -> None)
    | NodeKind.Stepper(spec) ->
        into [ "ActiveStep" ] (function
            | "ActiveStep" -> take SlotType.ofInt (fun v -> NodeKind.Stepper { spec with ActiveStep = v })
            | _ -> None)
    | NodeKind.Tabs(spec) ->
        into [ "ActiveIndex"; "ActiveTag" ] (function
            | "ActiveIndex" -> take SlotType.ofInt (fun v -> NodeKind.Tabs { spec with ActiveIndex = v })
            | "ActiveTag" -> take SlotType.ofString (fun v -> NodeKind.Tabs { spec with ActiveTag = Some v })
            | _ -> None)
    | NodeKind.Disclosure(spec) ->
        into [ "Open" ] (function
            | "Open" -> take SlotType.ofBool (fun v -> NodeKind.Disclosure { spec with Open = v })
            | _ -> None)
    | NodeKind.Modal(spec) ->
        into [ "Open" ] (function
            | "Open" -> take SlotType.ofBool (fun v -> NodeKind.Modal { spec with Open = v })
            | _ -> None)
    | NodeKind.Toast(spec) ->
        into [ "Open" ] (function
            | "Open" -> take SlotType.ofBool (fun v -> NodeKind.Toast { spec with Open = v })
            | _ -> None)
    | NodeKind.Button(spec) ->
        into [ "Disabled" ] (function
            | "Disabled" -> take SlotType.ofBool (fun v -> NodeKind.Button { spec with Disabled = Some v })
            | _ -> None)
    | NodeKind.Toggle(spec) ->
        into [ "Value"; "Disabled" ] (function
            | "Value" -> take SlotType.ofBool (fun v -> NodeKind.Toggle { spec with Value = v })
            | "Disabled" -> take SlotType.ofBool (fun v -> NodeKind.Toggle { spec with Disabled = Some v })
            | _ -> None)
    | NodeKind.Select(spec) ->
        into [ "Source"; "Value"; "Values"; "Disabled" ] (function
            | "Source" -> take SlotType.ofSelectOptions (fun v -> NodeKind.Select { spec with Source = v })
            // Phase 1962 — a multi-select has no `Value` slot (it carries
            // `Values`), so binding one there is refused rather than installed.
            | "Value" when not spec.Multiple ->
                take SlotType.ofString (fun v -> NodeKind.Select { spec with Value = Some v })
            | "Values" -> take SlotType.ofStringList (fun v -> NodeKind.Select { spec with Values = Some v })
            | "Disabled" -> take SlotType.ofBool (fun v -> NodeKind.Select { spec with Disabled = Some v })
            | _ -> None)
    | NodeKind.Form(spec) ->
        into [ "Disabled" ] (function
            | "Disabled" -> take SlotType.ofBool (fun v -> NodeKind.Form { spec with Disabled = Some v })
            | _ -> None)
    | NodeKind.FileUpload(spec) ->
        into [ "Disabled" ] (function
            | "Disabled" -> take SlotType.ofBool (fun v -> NodeKind.FileUpload { spec with Disabled = Some v })
            | _ -> None)
    | NodeKind.DataGrid(spec) ->
        into [ "Source"; "RowTotal" ] (function
            | "Source" -> take SlotType.ofRows (fun v -> NodeKind.DataGrid { spec with Source = v })
            | "RowTotal" -> take SlotType.ofInt (fun v -> NodeKind.DataGrid { spec with RowTotal = Some v })
            | _ -> None)
    | NodeKind.Chart(spec) ->
        into [ "Source" ] (function
            | "Source" -> take SlotType.ofRows (fun v -> NodeKind.Chart { spec with Source = v })
            | _ -> None)
    | NodeKind.Map(spec) ->
        into [ "Source" ] (function
            | "Source" -> take SlotType.ofMarkers (fun v -> NodeKind.Map { spec with Source = v })
            | _ -> None)
    | NodeKind.Embed(spec) ->
        into [ "Src" ] (function
            | "Src" ->
                take SlotType.ofString (fun v ->
                    NodeKind.Embed
                        { spec with
                            Src = Some v
                            SrcDoc = None })
            | _ -> None)
    | NodeKind.Image(spec) ->
        into [ "Src" ] (function
            | "Src" -> take SlotType.ofString (fun v -> NodeKind.Image { spec with Src = v })
            | _ -> None)
    | NodeKind.Media(spec) ->
        into [ "Src" ] (function
            | "Src" -> take SlotType.ofString (fun v -> NodeKind.Media { spec with Src = v })
            | _ -> None)
    | NodeKind.Link(spec) ->
        into [ "Href" ] (function
            | "Href" -> take SlotType.ofString (fun v -> NodeKind.Link { spec with Href = v })
            | _ -> None)
    // `On` is the switch's one selector; `stateKey` is only its compact wire
    // spelling, so writing `On` replaces a switch spelled either way.
    | NodeKind.Switch(spec) ->
        into [ "On" ] (function
            | "On" -> take SlotType.ofString (fun v -> NodeKind.Switch { spec with On = v })
            | _ -> None)
    | _ -> Error(slotNotFound kind (NodeId "_") slot)

/// The kind a binding written at `slot` of `target` makes. `ReplaceBinding` writes through it, and so
/// does an `UpdateProp` at a binding-typed member (§3.4, Phase 2966).
let private replaceBindingAt
    (target: NodeId)
    (slot: string)
    (value: SlotValue)
    (kind: NodeKind<'Msg>)
    : Result<NodeKind<'Msg>, ApplyError> =
    match dispatchReplaceBinding slot value kind with
    | Error err ->
        // Repair the slotNotFound id placeholder with the real target id.
        match err.Code with
        | ApplyErrorCode.SlotNotFound -> Error(slotNotFound kind target slot)
        | _ -> Error err
    | written -> written

/// An `UpdateProp` value at a binding-typed member, as the binding it writes: a wire value read by
/// the rule a `ReplaceBinding`'s `binding` is decoded with, and an in-process value no wire rule
/// reads (a typed binding) as it is.
let private slotValueOf (value: PropValue) : Result<SlotValue, string> =
    match JsonDecode.Coerce.tryBindingObj (PropValue.toObj value), value with
    | Ok b, _ -> Ok(SlotValue.Carried b)
#if !FABLE_COMPILER
    | Error _, PropValue.Native o -> Ok(SlotValue.Native o)
#endif
    | Error e, _ -> Error e.Message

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

/// A Layout holds children; every Display / Input / Visualisation leaf does not.
let private canHoldNode (n: Node<'Msg>) : bool = getChildren n.Kind |> Option.isSome

/// The keyed structural scope Core's apply engine and `IndexedTree` both run under.
let private structuralScope<'Msg> : OpScope<Node<'Msg>, NodeId> =
    OpScope.keyed keyedWitness canHoldNode nodeWitness coreIdw

/// The index state threaded through a multi-op script (`TreeOp.Batch` or
/// `Streaming.applyFold`, Phase 2621).
///
///  - `Off`: standalone single-op `Apply.apply` — no index is built, so single
///    field ops keep Phase 2060's single-pass allocation floor.
///  - `Unbuilt`: inside a script, and no index has been built for the current
///    tree yet (before the first structural op, or after an op that rewrote
///    subtrees outside Core's `SkeletonOp`: `EditNode`, `UpdateState`,
///    `ReplaceRoot`, or a descent into a keyed position). Built once on the
///    next structural op.
///  - `Fresh`: live `Fuaran.Core.IndexedTree` over `structuralScope`, carried
///    through each op by Core's `IndexedTree.apply` (`Ops.Index.afterOp`).
///  - `Repeated`: `IndexedTree.ofTree` refused the current tree with
///    `RepeatedId`; ops run on the unindexed tree (keyed-first, matching
///    single-op `Apply.apply`) without re-scanning for an index on every step.
type private IndexState<'Msg> =
    | Off
    | Unbuilt
    | Fresh of IndexedTree<Node<'Msg>, NodeId>
    | Repeated

let private invalidateIndex (state: IndexState<'Msg>) : IndexState<'Msg> =
    match state with
    | Off -> Off
    | _ -> Unbuilt

let private findNodeState (state: IndexState<'Msg>) (target: NodeId) (root: Node<'Msg>) : Node<'Msg> option =
    match state with
    | Fresh indexed -> Tree.Index.tryFind coreIdw target indexed.Index
    | _ -> findNode target root

/// `Introspect.nonStructuralAncestor` reading a live `Tree.NodeIndex` in
/// O(depth * log N) instead of walking the whole tree (Phase 2621).
let private nonStructuralAncestorIndexed
    (target: NodeId)
    (ix: Tree.NodeIndex<Node<'Msg>, NodeId>)
    : (NodeId * string * Node<'Msg> * bool) option =
    let (NodeId targetRaw) = target

    let rec follow (node: Node<'Msg>) (below: NodeId list) =
        match below with
        | [] -> None
        | nextId :: rest ->
            let (NodeId next) = nextId

            let keyed =
                Fuaran.UI.NodeChildren.children Fuaran.UI.NodeChildren.Reach.nonStructural node

            if List.isEmpty keyed then
                match Tree.Index.tryFind coreIdw nextId ix with
                | Some child -> follow child rest
                | None -> None
            else
                match
                    nonStructuralPositions node
                    |> List.tryFind (fun (_, positioned) -> positioned.Id = next)
                with
                | Some(label, positioned) -> Some(NodeId node.Id, label, positioned, positioned.Id = targetRaw)
                | None ->
                    match Tree.Index.tryFind coreIdw nextId ix with
                    | Some child -> follow child rest
                    | None -> None

    match Tree.Index.path coreIdw target ix, Tree.Index.tryFind coreIdw ix.Root ix with
    | Some(_ :: below), Some root -> follow root below
    | _ -> None

let private isAncestorOfIndexed
    (ancestorId: NodeId)
    (descendantId: NodeId)
    (ix: Tree.NodeIndex<Node<'Msg>, NodeId>)
    : bool =
    Tree.Index.path coreIdw descendantId ix
    |> Option.exists (List.contains ancestorId)

/// `graftCollision` reading a live `Tree.NodeIndex` in O(|graft| log N)
/// instead of walking the whole tree (Phase 2621).
let private graftCollisionIndexed (ix: Tree.NodeIndex<Node<'Msg>, NodeId>) (incoming: Node<'Msg>) : NodeId option =
    let ids = Tree.idsKeyed nodeWitness keyedWitness incoming
    let held = ids |> List.filter (fun i -> ix.ById.ContainsKey(coreIdw.ToString i))
    Tree.firstRepeatedId coreIdw held ids

/// Shared structural-op dispatch and rejection-to-`ApplyError` mapping over
/// either Core's unindexed `Ops.apply` or its indexed `IndexedTree.apply`.
let private dispatchStructural<'Msg, 'Out>
    (findNodeIn: NodeId -> Node<'Msg> option)
    (isAncestorIn: NodeId -> NodeId -> bool)
    (run: SkeletonOp<Node<'Msg>, NodeId> -> (Rejection<NodeId> -> ApplyError) -> Result<'Out, ApplyError>)
    (op: StructuralOp<'Msg>)
    : Result<'Out, ApplyError> =
    // `NotAContainer` against an existing parent → UI's kind-aware ChildlessKind.
    let childlessOrParent (pid: NodeId) : ApplyError =
        match findNodeIn pid with
        | Some n -> childlessKind n.Kind pid
        | None -> parentNotFound pid

    let unmapped (rej: Fuaran.Core.Rejection<NodeId>) : ApplyError =
        kindMismatch (sprintf "Structural op rejected: %A" rej) ApplyHint.empty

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
        match findNodeIn parentId with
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
        elif isAncestorIn target newParentId then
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

/// The structural four against the root it is HANDED — Core's engine, the UI
/// error mapping, and nothing about non-structural positions. Called by
/// `applyStructural` with the whole tree in the ordinary case, and with a keyed
/// position's subtree on a descent; it cannot tell the difference, which is what
/// makes the descent a reuse rather than a second engine.
let private applyStructuralHere (op: StructuralOp<'Msg>) (root: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    let run (coreOp: Fuaran.Core.SkeletonOp<Node<'Msg>, NodeId>) (mapRej: Fuaran.Core.Rejection<NodeId> -> ApplyError) =
        // The KEYED engine (fuaran-core Phase 286): it locates through every
        // position `keyedWitness` declares and edits through `nodew.Children`,
        // so its duplicate-id refusal sees a switch case, an error-boundary
        // arm, a state alternative and a slot argument on BOTH sides of a
        // graft — the check the tier used to run as its own pre-pass.
        match Fuaran.Core.Ops.apply Policy.none structuralScope coreOp root with
        | Ok updated -> Ok updated
        | Error rej -> Error(mapRej rej)

    dispatchStructural (fun id -> findNode id root) (fun a b -> isAncestorOf a b root) run op

/// The indexed twin of `applyStructuralHere` (Phase 2621): runs Core's
/// `IndexedTree.apply` over `indexed`, returning the updated `IndexedTree`.
let private applyStructuralHereIndexed
    (op: StructuralOp<'Msg>)
    (indexed: IndexedTree<Node<'Msg>, NodeId>)
    : Result<IndexedTree<Node<'Msg>, NodeId>, ApplyError> =
    let run (coreOp: Fuaran.Core.SkeletonOp<Node<'Msg>, NodeId>) (mapRej: Fuaran.Core.Rejection<NodeId> -> ApplyError) =
        match IndexedTree.apply Policy.none coreOp indexed with
        | Ok updated -> Ok updated
        | Error rej -> Error(mapRej rej)

    dispatchStructural
        (fun id -> Tree.Index.tryFind coreIdw id indexed.Index)
        (fun a b -> isAncestorOfIndexed a b indexed.Index)
        run
        op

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
    | None, inside -> applyStructuralInside op located inside root

and private applyStructuralInside
    (op: StructuralOp<'Msg>)
    (located: (NodeId * (NodeId * string * Node<'Msg> * bool) option) list)
    (inside: (NodeId * NodeId * string * Node<'Msg> * bool) list)
    (root: Node<'Msg>)
    : Result<Node<'Msg>, ApplyError> =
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

/// Apply a structural op using the threaded `IndexState`: builds the index
/// once when entering from `Unbuilt`, runs `IndexedTree.apply` when `Fresh`,
/// and falls back to `applyStructural` when `Off` or when the base tree holds
/// a repeated id (`Repeated`).
let private applyStructuralState
    (state: IndexState<'Msg>)
    (op: StructuralOp<'Msg>)
    (root: Node<'Msg>)
    : Result<Node<'Msg> * IndexState<'Msg>, ApplyError> =
    let indexedOpt, resolvedState =
        match state with
        | Off -> None, Off
        | Repeated -> None, Repeated
        | Fresh ix -> Some ix, Fresh ix
        | Unbuilt ->
            match IndexedTree.ofTree structuralScope root with
            | Ok ix -> Some ix, Fresh ix
            | Error _ -> None, Repeated

    match indexedOpt with
    | None ->
        applyStructural op root
        |> Result.map (fun updated ->
            let nextState =
                match resolvedState, op with
                | Repeated, StructuralOp.RemoveNode _ -> Unbuilt
                | _ -> resolvedState

            updated, nextState)
    | Some indexed ->
        let located =
            structuralOpTargets op
            |> List.map (fun id -> id, nonStructuralAncestorIndexed id indexed.Index)

        let insidePositions =
            located
            |> List.choose (fun (id, loc) -> loc |> Option.map (fun (h, label, sub, isAt) -> id, h, label, sub, isAt))

        let incomingCollision =
            match op with
            | StructuralOp.InsertChild(_, child) when not (List.isEmpty insidePositions) ->
                graftCollisionIndexed indexed.Index child
            | _ -> None

        match incomingCollision, insidePositions with
        | Some dup, _ -> Error(duplicateNodeId dup)
        | None, [] ->
            applyStructuralHereIndexed op indexed
            |> Result.map (fun nextIndexed -> nextIndexed.Tree, Fresh nextIndexed)
        | None, inside ->
            applyStructuralInside op located inside root
            |> Result.map (fun updated -> updated, Unbuilt)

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

/// Shape-preserving `rewriteNode` that carries a live `IndexedTree` forward via
/// `SkeletonOp.UpdateNode` when one is already held, and stays on Phase 2060's
/// single-pass `rewriteNode` otherwise (never building an index for field ops).
let private rewriteNodeState
    (state: IndexState<'Msg>)
    (target: NodeId)
    (rewrite: Node<'Msg> -> Result<Node<'Msg>, ApplyError>)
    (root: Node<'Msg>)
    : Result<Node<'Msg> * IndexState<'Msg>, ApplyError> =
    match state with
    | Fresh indexed ->
        match Tree.Index.tryFind coreIdw target indexed.Index with
        | None -> Error(nodeNotFound target)
        | Some targetNode ->
            match rewrite targetNode with
            | Error err -> Error err
            | Ok rewritten ->
                match IndexedTree.apply Policy.none (SkeletonOp.UpdateNode rewritten) indexed with
                | Ok nextIndexed -> Ok(nextIndexed.Tree, Fresh nextIndexed)
                | Error _ ->
                    rewriteNode target (fun _ -> Ok rewritten) root
                    |> Result.map (fun t -> t, Unbuilt)
    | Off
    | Unbuilt
    | Repeated -> rewriteNode target rewrite root |> Result.map (fun t -> t, state)

/// `rewriteNodeState` for a shape-preserving edit that cannot refuse.
let private setNodeState
    (state: IndexState<'Msg>)
    (target: NodeId)
    (edit: Node<'Msg> -> Node<'Msg>)
    (root: Node<'Msg>)
    : Result<Node<'Msg> * IndexState<'Msg>, ApplyError> =
    rewriteNodeState state target (edit >> Ok) root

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
/// a default is to be judged. A member written in a compact spelling is the binding that spelling
/// stands for (Phase 2956): a `State` at `Switch.On` with no default is written `stateKey` (§3.2),
/// so a default its slot could not read is carried there, and written with the binding (§5).
let private typedAt (written: Node<'Msg>) (at: PathSegment list) : Lazy<JVal option> =
    lazy
        (let typed = Fuaran.UI.Generated.encodeNodeJson written

         match JsonDecode.jvalAt at typed with
         | Some _ as found -> found
         | None -> JsonDecode.compactBindingAt (List.rev at) typed)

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

/// One op, with the op's kept-member slot (`[]` for an op an author built) and
/// the threaded `IndexState`. The block above says what each op does to a
/// node's kept members.
let rec private applyOneState
    (kept: Kept)
    (state: IndexState<'Msg>)
    (op: TreeOp<'Msg>)
    (root: Node<'Msg>)
    : Result<Node<'Msg> * IndexState<'Msg>, ApplyError> =
    match op with
    | TreeOp.EditNode(target, newKind) ->
        let brought = keptUnder [ PathSegment.Key "newKind" ] kept

        setNode target (fun n -> { n with Kind = newKind } |> rekeep [ PathSegment.Key "kind" ] brought) root
        |> Result.map (fun updated -> updated, invalidateIndex state)

    | TreeOp.UpdateProp(target, path, value) ->
        let v = PropValue.toObj value

        match parsePath path with
        | Error reason ->
            // Grammar violation. Resolve the target (when present) purely to
            // enrich the hint with the kind's addressable paths.
            let resolvedKind = findNodeState state target root |> Option.map _.Kind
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
            |> rewriteNodeState state target (fun targetNode ->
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
                    // Top-level path (Phase 2965): the generated reach table first - an excluded
                    // member is refused, a member the table writes is written - then the per-kind
                    // hand dispatch, which also keeps the retired names it reaches (§3.4).
                    let declared =
                        Map.tryFind (Fuaran.UI.KindPolicy.wireKindName targetNode.Kind) UpdatePropReach.members
                        |> Option.bind (Map.tryFind field)

                    let outcome =
                        match declared with
                        | Some UpdatePropReach.Reach.Excluded -> NotSupportedYet
                        // A binding-typed member applies as the ReplaceBinding naming it as its
                        // slot (§3.4, Phase 2966): one write, so the two ops make one tree.
                        | Some UpdatePropReach.Reach.Binding ->
                            match slotValueOf value with
                            | Error detail -> TypeMismatch detail
                            | Ok slotValue ->
                                match replaceBindingAt target field slotValue targetNode.Kind with
                                | Ok newKind -> Updated newKind
                                | Error err -> Refused err
                        | _ ->
                            match UpdatePropReach.write reader field v targetNode.Kind with
                            | Some(Ok newKind) -> Updated newKind
                            | Some(Error detail) when detail.StartsWith(limitPrefix, System.StringComparison.Ordinal) ->
                                OverLimit(detail.Substring(limitPrefix.Length))
                            | Some(Error detail) -> TypeMismatch detail
                            | None -> dispatchUpdateField field v targetNode.Kind

                    match outcome with
                    | Updated newKind -> finish newKind
                    // A declared member no arm writes yet is not FieldNotFound (§3.4, D56).
                    | UnknownField when declared.IsSome -> Error(pathNotSupportedYet targetNode.Kind target field)
                    | UnknownField ->
                        let otherNodes = nodesWithField field root |> List.filter (fun id -> id <> target)

                        Error(fieldNotFound targetNode.Kind target field otherNodes)
                    | NotSupportedYet -> Error(pathNotSupportedYet targetNode.Kind target field)
                    | TypeMismatch detail -> valueTypeMismatch detail
                    | Refused err -> Error err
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
        |> rewriteNodeState state target (fun targetNode ->
            replaceBindingAt target slot (SlotValue.Carried binding) targetNode.Kind
            |> Result.bind (fun newKind ->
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
                | None -> Ok written))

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

        setNodeState
            state
            target
            (fun n -> { n with Style = normalised } |> rekeep [ PathSegment.Key "style" ] brought)
            root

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

        setNodeState state target patch root

    | TreeOp.UpdateState(target, stateBehaviour) ->
        // Same normalisation as UpdateStyle — an all-`None` StateBehaviour is
        // the canonical `None` envelope slot.
        let normalised =
            if
                stateBehaviour.OnLoading.IsNone
                && stateBehaviour.OnEmpty.IsNone
                && stateBehaviour.OnError.IsNone
            then
                None
            else
                Some stateBehaviour

        let brought = keptUnder [ PathSegment.Key "state" ] kept

        setNode target (fun n -> { n with State = normalised } |> rekeep [ PathSegment.Key "state" ] brought) root
        |> Result.map (fun updated -> updated, invalidateIndex state)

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

        setNodeState
            state
            target
            (fun n ->
                { n with Accessibility = normalised }
                |> rekeep [ PathSegment.Key "accessibility" ] brought)
            root

    | TreeOp.UpdateTooltip(target, tooltip) ->
        let brought = keptUnder [ PathSegment.Key "tooltip" ] kept

        setNodeState
            state
            target
            (fun n -> { n with Tooltip = tooltip } |> rekeep [ PathSegment.Key "tooltip" ] brought)
            root

    | TreeOp.AppendText(target, delta) ->
        // Phase 2537 — append a string delta to the literal text of a `Text`
        // or `Markdown` node; every other kind and every non-literal text
        // source is refused with `KindMismatch`.
        root
        |> rewriteNodeState state target (fun targetNode ->
            let refusal (detail: string) =
                Error(
                    kindMismatch
                        (sprintf
                            "AppendText on node '%s' (%s): %s"
                            (match target with
                             | NodeId s -> s)
                            (kindName targetNode.Kind)
                            detail)
                        { ApplyHint.empty with
                            NodeKind = Some(kindName targetNode.Kind)
                            Suggestion =
                                Some
                                    "AppendText applies only to Text and Markdown nodes whose Text is a Literal; use UpdateProp or EditNode for other kinds or non-literal text." }
                )

            match targetNode.Kind with
            | NodeKind.Text spec ->
                match spec.Text with
                | TextSource.Literal existing ->
                    Ok
                        { targetNode with
                            Kind =
                                NodeKind.Text
                                    { spec with
                                        Text = TextSource.Literal(existing + delta) } }
                | _ -> refusal "target Text node does not carry a Literal text source"
            | NodeKind.Markdown spec ->
                match spec.Text with
                | TextSource.Literal existing ->
                    Ok
                        { targetNode with
                            Kind =
                                NodeKind.Markdown
                                    { spec with
                                        Text = TextSource.Literal(existing + delta) } }
                | _ -> refusal "target Markdown node does not carry a Literal text source"
            | _ -> refusal "AppendText targets only Text and Markdown nodes")

    // The structural legs run through `Fuaran.Core.Ops` / `IndexedTree` (Phase 379 / Phase 2621).
    // See the Core.Ops delegation block above for the witnesses + rejection mapping.
    | TreeOp.InsertChild(parentId, child) -> applyStructuralState state (StructuralOp.InsertChild(parentId, child)) root
    | TreeOp.RemoveNode target -> applyStructuralState state (StructuralOp.RemoveNode target) root
    | TreeOp.MoveNode(target, newParentId) ->
        applyStructuralState state (StructuralOp.MoveNode(target, newParentId)) root
    | TreeOp.ReorderChildren(parentId, newOrder) ->
        applyStructuralState state (StructuralOp.ReorderChildren(parentId, newOrder)) root

    | TreeOp.ReplaceRoot node ->
        // The whole-tree swap: the only op that legally changes the root node id.
        Ok(node, invalidateIndex state)

    | TreeOp.Batch inner ->
        // Build the index once per batch script (on its first structural op) and
        // thread it across every inner step; nested batches share the live index.
        let startState =
            match state with
            | Off -> Unbuilt
            | other -> other

        let rec loop idx curTree curState remaining =
            match remaining with
            | [] -> Ok(curTree, curState)
            | next :: rest ->
                match
                    applyOneState
                        (keptUnder [ PathSegment.Key "ops"; PathSegment.Index idx ] kept)
                        curState
                        next
                        curTree
                with
                | Ok(updated, nextState) -> loop (idx + 1) updated nextState rest
                | Error err ->
                    Error
                        { err with
                            Code = ApplyErrorCode.BatchAborted idx
                            Message = sprintf "Batch aborted at inner op #%d: %s" idx err.Message }

        match loop 0 root startState inner with
        | Ok(updated, nextState) -> Ok(updated, nextState)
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
// identity and dropped with it; Fable keeps the same weak-identity cache in a
// JS `WeakMap` (Phase 2621, mirroring `PreparedSources.fs`) so progressive
// Fable tree builds stay linear rather than re-measuring the tree per insert.

#if FABLE_COMPILER
[<Fable.Core.Emit("new WeakMap()")>]
let private newWeakMap () : obj = Fable.Core.Util.jsNative

[<Fable.Core.Emit("$0.get($1)")>]
let private weakGet (_map: obj) (_key: obj) : obj = Fable.Core.Util.jsNative

[<Fable.Core.Emit("$0.set($1, $2)")>]
let private weakSet (_map: obj) (_key: obj) (_value: obj) : unit = Fable.Core.Util.jsNative

[<Fable.Core.Emit("$0 !== null && $0 !== undefined && (typeof $0 === 'object' || typeof $0 === 'function')")>]
let private isWeakKey (_key: obj) : bool = Fable.Core.Util.jsNative

let private known: obj = newWeakMap ()

let private recall (tree: Node<'Msg>) : TreeMetrics option =
    let key = box tree

    if not (isWeakKey key) then
        None
    else
        let held = weakGet known key

        if isNull held then None else Some(unbox<TreeMetrics> held)

let private remember (tree: Node<'Msg>) (metrics: TreeMetrics) : unit =
    let key = box tree

    if isWeakKey key then
        weakSet known key (box metrics)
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
/// `parentDepthOf` resolves the insert parent's depth (from the live index in
/// O(depth log N) when available, or via `Introspect.depthOf` otherwise).
let private metricsAfterWith
    (parentDepthOf: NodeId -> int option)
    (op: TreeOp<'Msg>)
    (root: Node<'Msg>)
    (updated: Node<'Msg>)
    : TreeMetrics =
    match op with
    | TreeOp.ReplaceRoot node -> measure node
    | TreeOp.InsertChild(parentId, child) ->
        match recall root, parentDepthOf parentId with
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
    | TreeOp.AppendText _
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

/// One op with its kept-member slot and threaded `IndexState`, then the §21
/// limits and the installed-id check.
let private applyWithState
    (kept: Kept)
    (state: IndexState<'Msg>)
    (op: TreeOp<'Msg>)
    (root: Node<'Msg>)
    : Result<Node<'Msg> * IndexState<'Msg>, ApplyError> =
    match applyOneState kept state op root with
    | Error err -> Error err
    | Ok(updated, nextState) ->
        let limited =
            if opCanGrow op then
                let parentDepthOf (parentId: NodeId) =
                    match state, nextState with
                    | Fresh indexed, _ -> Tree.Index.depth coreIdw parentId indexed.Index
                    | _, Fresh indexed -> Tree.Index.depth coreIdw parentId indexed.Index
                    | _ -> Introspect.depthOf parentId root

                let metrics = metricsAfterWith parentDepthOf op root updated
                remember updated metrics
                checkTreeLimits metrics updated
            else
                if keepsShape op then
                    recall root |> Option.iter (remember updated)

                Ok updated

        limited
        |> Result.bind (checkInstalledIds op)
        |> Result.map (fun tree -> tree, nextState)

/// One op with its kept-member slot, then the §21 limits and the installed-id check.
let private applyWith (kept: Kept) (op: TreeOp<'Msg>) (root: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    applyWithState kept Off op root |> Result.map fst

/// Fold an ordered op list against `initial`, threading one `IndexedTree` across
/// the fold (Phase 2621) so progressive builds pay the op rather than walking
/// the whole tree per insert. Each step runs the full `apply` pipeline (the op,
/// §21 limits, and §8.1 installed-id uniqueness) and stops at the first refusal.
let internal applyFold (ops: TreeOp<'Msg> list) (initial: Node<'Msg>) : Result<Node<'Msg>, ApplyError> =
    let rec go (state: IndexState<'Msg>) (current: Node<'Msg>) (remaining: TreeOp<'Msg> list) =
        match remaining with
        | [] -> Ok current
        | op :: rest ->
            match applyWithState [] state op current with
            | Error err -> Error err
            | Ok(nextTree, nextState) -> go nextState nextTree rest

    go Unbuilt initial ops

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

// ─── The page apply path (Phase 2552, WIRE_FORMAT §32.9) ──────────────────
//
// A stored page (`Fuaran.UI.PageDocument`) is signed and loaded under the binding
// rule (§32.3: every query names a request, every request is named) and the page
// rules (§32.6: a data-bearing source names a request, and carries no inline
// rows). An op applied to the page's tree afterwards could break either, and the
// tree engine above does not know it is holding a page. `PageDocument.applyOps`
// does: it applies through `apply`, re-runs both rules over the result after each
// op, and refuses the first op that breaks one, by the rule's name, with the
// document unchanged. A tree that is not a page goes through `apply` exactly as
// before.
//
// Here rather than beside `Fuaran.UI.PageDocument` because the op type and its
// engine live in this package, which references the tier; the rules it re-runs
// are the tier's own (`PageDocument.defects`, `PreEmitValidate.pageRuleDefects`)
// and not the validator's whole page mode, whose ordinary walk judges more than a
// page rests on. Fable-clean.

/// A rule a stored page rests on, as the apply path names it. The name is the
/// rule's existing token: the validator case for the two page rules (FUARAN166,
/// FUARAN167), the codec's defect for the two halves of the binding rule.
[<RequireQualifiedAccess>]
type PageRule =
    /// §32.6, FUARAN166: a data-bearing slot is not a `Query` naming a request.
    | PageSourceNotRequest
    /// §32.6, FUARAN167: a data-bearing slot carries inline data.
    | PageInlineRows
    /// §32.3: a `Query` names a key the sidecar does not hold.
    | DanglingRequestKey
    /// §32.3: the sidecar holds a key no `Query` names.
    | UnnamedRequest

[<RequireQualifiedAccess>]
module PageRule =

    /// Every rule, in the order a refusal reports them: the page rules in walk
    /// order, then the binding rule.
    let all: PageRule list =
        [ PageRule.PageSourceNotRequest
          PageRule.PageInlineRows
          PageRule.DanglingRequestKey
          PageRule.UnnamedRequest ]

    /// The rule's code, the token an error envelope carries.
    let name (rule: PageRule) : string =
        match rule with
        | PageRule.PageSourceNotRequest -> "PageSourceNotRequest"
        | PageRule.PageInlineRows -> "PageInlineRows"
        | PageRule.DanglingRequestKey -> "DanglingRequestKey"
        | PageRule.UnnamedRequest -> "UnnamedRequest"

    /// Where the rule is stated.
    let source (rule: PageRule) : string =
        match rule with
        | PageRule.PageSourceNotRequest -> "FUARAN166, WIRE_FORMAT §32.6"
        | PageRule.PageInlineRows -> "FUARAN167, WIRE_FORMAT §32.6"
        | PageRule.DanglingRequestKey
        | PageRule.UnnamedRequest -> "the binding rule, WIRE_FORMAT §32.3"

    /// The repair, naming the rule: the suggestion an error envelope carries.
    let hint (rule: PageRule) : string =
        let repair =
            match rule with
            | PageRule.PageSourceNotRequest ->
                "a data-bearing source in a page names a request; bind the slot as a Query on a key the page's sidecar holds"
            | PageRule.PageInlineRows ->
                "a page carries no inline rows; keep the slot's Query on its request, and change the data behind the request instead"
            | PageRule.DanglingRequestKey ->
                "every Query in a page names a request; name a key the sidecar holds, or add the request first"
            | PageRule.UnnamedRequest ->
                "every request in a page is named by some Query; keep a node that names it, or remove the node and its request together, as a page layer does"

        name rule + " (" + source rule + "): " + repair

/// One break of a page rule, by name: the node and slot it is at, or the
/// request key it concerns, and the message that describes it.
type PageRuleBreach =
    {
        Rule: PageRule
        NodeId: string option
        /// The node's wire kind, when the breach is at a node's slot.
        Kind: string option
        Slot: string option
        Key: string option
        Message: string
    }

/// Why `PageDocument.applyOps` refused. The document is unchanged in every case.
[<RequireQualifiedAccess>]
type PageApplyRefusal =
    /// The page handed in already breaks a rule; no op was applied.
    | PageInvalid of breaches: PageRuleBreach list
    /// The tree engine refused op `index` (0-based).
    | OpRefused of index: int * error: ApplyError
    /// Op `index` (0-based) applied, and the page it leaves breaks a rule:
    /// every breach, the page rules in walk order, then the binding rule.
    | RulesBroken of index: int * breaches: PageRuleBreach list

[<RequireQualifiedAccess>]
module PageDocument =

    let private ofDefect (d: Fuaran.UI.PreEmitValidate.PreEmitDefect) : PageRuleBreach option =
        let _, _, message = Fuaran.UI.PreEmitValidate.describe d

        let at rule nodeId kind slot =
            Some
                { Rule = rule
                  NodeId = Some nodeId
                  Kind = Some kind
                  Slot = Some slot
                  Key = None
                  Message = message }

        match d with
        | Fuaran.UI.PreEmitValidate.PreEmitDefect.PageSourceNotRequest(nodeId, kind, slot, _) ->
            at PageRule.PageSourceNotRequest nodeId kind slot
        | Fuaran.UI.PreEmitValidate.PreEmitDefect.PageInlineRows(nodeId, kind, slot) ->
            at PageRule.PageInlineRows nodeId kind slot
        // `pageRuleDefects` raises the two page rules and nothing else.
        | _ -> None

    let private ofUnbound (d: Fuaran.UI.PageDocumentDefect) : PageRuleBreach =
        match d with
        | Fuaran.UI.PageDocumentDefect.DanglingRequestKey(nodeId, key) ->
            { Rule = PageRule.DanglingRequestKey
              NodeId = Some nodeId
              Kind = None
              Slot = None
              Key = Some key
              Message =
                "node '"
                + nodeId
                + "' reads the Query '"
                + key
                + "', and the page's sidecar holds no such request" }
        | Fuaran.UI.PageDocumentDefect.UnnamedRequest key ->
            { Rule = PageRule.UnnamedRequest
              NodeId = None
              Kind = None
              Slot = None
              Key = Some key
              Message =
                "the page's sidecar holds the request '"
                + key
                + "', and no Query in the tree names it" }

    /// Every break of the rules a stored page rests on: the page rules
    /// (`PreEmitValidate.pageRuleDefects`) in walk order, then the binding rule
    /// (`PageDocument.defects`). Empty for a page that holds to both.
    let breaches (doc: Fuaran.UI.PageDocument) : PageRuleBreach list =
        let keys = doc.Requests |> Map.toList |> List.map fst |> Set.ofList

        (Fuaran.UI.PreEmitValidate.pageRuleDefects keys doc.Tree |> List.choose ofDefect)
        @ (Fuaran.UI.PageDocument.defects doc |> List.map ofUnbound)

    /// Apply `ops` to the page's tree in order, through `apply`, holding the page
    /// to its rules after every op. The first op the engine refuses, or whose
    /// result breaks a rule, refuses the whole call by index and by the rule's
    /// name, and nothing is applied: the caller's document is the document. The
    /// sidecar and the provenance are carried unchanged.
    let applyOps
        (ops: TreeOp<obj> list)
        (doc: Fuaran.UI.PageDocument)
        : Result<Fuaran.UI.PageDocument, PageApplyRefusal> =
        let rec go (index: int) (current: Fuaran.UI.PageDocument) (rest: TreeOp<obj> list) =
            match rest with
            | [] -> Ok current
            | op :: tail ->
                match apply op current.Tree with
                | Error e -> Error(PageApplyRefusal.OpRefused(index, e))
                | Ok tree ->
                    let next = { current with Tree = tree }

                    match breaches next with
                    | [] -> go (index + 1) next tail
                    | found -> Error(PageApplyRefusal.RulesBroken(index, found))

        match breaches doc with
        | [] -> go 0 doc ops
        | found -> Error(PageApplyRefusal.PageInvalid found)
