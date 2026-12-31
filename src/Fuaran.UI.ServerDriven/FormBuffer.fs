module Fuaran.UI.ServerDriven.FormBuffer

open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Ops.Introspect
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver
open Fuaran.UI.Ops.ActionInvocation

module SubmitPayload = Fuaran.UI.Renderer.SubmitPayload

// ============================================================================
//  Form / input / local-state buffer flush (Phase 152, Track C — the form
//  policy). Pairs with Phase 156 (validation) + Phase 158 QW3 (debounce).
//
//  ── Policy (b): client-buffered, server sees only the flush ────────────────
//  A `Binding.Local` field is the Fable tier's per-NodeId `useState` buffer. In
//  the server-driven tier there is no client `useState`; the field's **live DOM
//  value IS the buffer** (the generic shim does not round-trip its
//  `change` / `input` per keystroke — `Driver.step` already classifies a
//  form-field change as legitimate-but-no-server-action, the policy-(b) floor).
//  The server sees the buffer only on a **flush**:
//
//    • `onSubmit` — the form submit. The shim harvests every `data-fuaran-field`
//      value into the submit payload (keyed by field id); this module turns each
//      `Binding.Local` field's buffered value into its `OnCommit` action, folds
//      them (atomically, before the form's `OnSubmit`), then re-renders + diffs
//      → only the changed nodes patch.
//    • `Action.CommitLocal fieldId` — an explicit "Apply" button (the
//      `LocalFlushTrigger.OnCommitAction` analogue). The shim marks the button
//      `data-fuaran-commit` and harvests just that field; this module flushes it.
//
//  ── What is and isn't part of the protocol ─────────────────────────────────
//  Only `Binding.Local` value bindings flush here — that is the per-field buffer
//  the policy is about. A non-`Local` field binding (`Static` / `State` / …) is
//  NOT buffered by this protocol: it never had a client buffer, so a form built
//  from non-`Local` fields behaves exactly as the pre-policy 152 path (only
//  `OnSubmit` fires — the existing Phase 156 tests rely on this). This keeps the
//  flush additive: enabling the buffer protocol cannot change a non-`Local`
//  form's behaviour.
//
//  ── Submit payload (Phase 820) ─────────────────────────────────────────────
//  A `Call` / `Notify` in the form's `OnSubmit` receives the harvested field
//  values as its payload, keyed by field id — the HTML prior ("submitting
//  posts the fields") made real on the existing harvest. `submitFields`
//  projects the untrusted flush payload onto the DECLARED fields;
//  `SubmitPayload.attachToAction` merges them into any `Notify` payload under
//  a "fields" key, and the OnSubmit action folds with the Phase 820 submit
//  body so a `Call` reaches the host's `InterpretSubmitCall` seam with
//  `{"fields": {…}}`. No wire change; the Local/CommitLocal ceremony remains
//  the precision path.
//
//  Pure + Fable-clean where it can be: `fieldFlushAction` / `commitActions` are
//  functions of `(field, value)` → `Action`; the `step` wrapper reuses the
//  shipped `Driver.applyResolvedActions` + `FormValidation` (declared
//  enforcement + field-error lowering) so the trust floor (G1 + Phase 156) is
//  shared, not re-implemented.
// ============================================================================

// ─── wire-value coercion (the buffered DOM value off the wire) ────────────────

let private asStr (v: LiveValue) : string option =
    match v with
    | LiveValue.Str s -> Some s
    | LiveValue.Num n -> Some(string n)
    | LiveValue.Bool b -> Some(if b then "true" else "false")
    | LiveValue.Null -> None

// ─── per-field flush ──────────────────────────────────────────────────────────

/// What a `Local`'s `onCommit` answered, as the action to dispatch. An author's
/// handler (`binding.local`) answers its boxed `Action<'Msg>`. A tree DECODED from
/// the wire has no handler: where the document carried `"onCommit":"<closure>"`,
/// both decoders keep the slot `Some` (so the tree re-encodes the member it read)
/// with a stand-in that answers the sentinel string itself. That answer is "no
/// handler here", never an action, so it flushes nothing; a decoded `Local`
/// commits through its declared `commitTo` alone (the decoder refuses the two
/// together). Phase 2431 — before, the `unbox` threw `InvalidCastException` and
/// took the whole submit down with it, declared writes included. Any other
/// answer is still unboxed, so an in-process handler of the wrong type stays loud.
let private authoredCommit (answer: obj) : Action<'Msg> option =
    match answer with
    | :? string as s when s = "<closure>" -> None
    | a -> Some(unbox<Action<'Msg>> a)

/// The flush `Action` for one `Binding.Local` field given its buffered wire
/// value. Recovers the author's typed flush handler from the field's `Local`
/// binding (`OnCommit`, obj-erased the same way `Action.Call`'s `onResult` is —
/// see `binding.local`) by parsing the buffered string through the binding's own
/// `Parse`. `None` when the field is not `Local` (not part of the buffer
/// protocol — see the module header) or the buffer fails to parse (a malformed
/// value flushes to nothing rather than mutating).
let fieldFlushAction (field: FormField<'Msg>) (value: LiveValue) : Action<'Msg> option =
    // Positional Local since the swap.
    //
    // Fuaran-UI Phase 1538 — a `Local` has TWO possible commit destinations now,
    // and this tier expresses the declared one as `Action.SetState`, which is
    // the same write the client renderer performs through `writeBackTo` and
    // travels through the same gated dispatch as any other action. Before, an
    // absent `onCommit` flushed to nothing, so a wire-authored buffer on a
    // server-driven form buffered a value and then dropped it.
    //
    // Both present is a decode refusal, so it can only be an in-process tree
    // someone built by hand; both are run, in a `Chain`, matching the client
    // renderer rather than picking a winner the two tiers might pick differently.
    let commitOf
        (parse: string -> Result<'T, string>)
        (onCommit: ('T -> obj) option)
        (commitTo: string option)
        (s: string)
        : Action<'Msg> option =
        match parse s with
        | Error _ -> None
        | Ok t ->
            let dispatched = onCommit |> Option.bind (fun oc -> authoredCommit (oc t))

            let declared =
                commitTo
                |> Option.map (fun key ->
                    Action.SetState(key, Some(Fuaran.UI.HostPrelude.LocalCodec.jvalOf (box t)), None))

            match dispatched, declared with
            | Some a, Some b -> Some(Action.Chain [ a; b ])
            | Some a, None -> Some a
            | None, Some b -> Some b
            | None, None -> None

    match field.Kind with
    | FormFieldKind.Text(FieldView.Text(Some(Binding.Local(_, _, _, oc, p, _, ct))), _)
    | FormFieldKind.TextArea(FieldView.Text(Some(Binding.Local(_, _, _, oc, p, _, ct))), _, _) ->
        asStr value |> Option.bind (commitOf p oc ct)
    | FormFieldKind.Number(FieldView.Number(Some(Binding.Local(_, _, _, oc, p, _, ct))), _)
    | FormFieldKind.RangedNumber(FieldView.Number(Some(Binding.Local(_, _, _, oc, p, _, ct))), _, _, _, _)
    | FormFieldKind.Slider(_, _, _, _, _, FieldView.Number(Some(Binding.Local(_, _, _, oc, p, _, ct)))) ->
        asStr value |> Option.bind (commitOf p oc ct)
    // Non-`Local` fields are not buffered by this protocol; other field shapes
    // (Checkbox / Choice / Segmented) carry no `Local` value binding.
    | _ -> None

let private resolvesTrueEmpty (b: Binding<bool> option) : bool =
    b
    |> Option.bind (Fuaran.UI.Renderer.BindingResolver.tryResolve Fuaran.UI.Renderer.BindingResolver.empty)
    |> Option.defaultValue false

/// The flush actions for every `Binding.Local` field of a form whose buffered
/// value rode in on the flush payload (`Map<fieldId, LiveValue>`). In field
/// declaration order, so `update` folds them deterministically. Disabled fields
/// (or fields inside a disabled form) are suppressed (Phase 3364, D108).
let commitActions (form: FormSpec<'Msg>) (values: Map<string, LiveValue>) : Action<'Msg> list =
    if resolvesTrueEmpty form.Disabled then
        []
    else
        form.Fields
        |> List.filter (fun f -> not (resolvesTrueEmpty f.Disabled))
        |> List.choose (fun field -> Map.tryFind field.Id values |> Option.bind (fieldFlushAction field))

// ─── the submit payload (Phase 820) ──────────────────────────────────────────

/// A harvested `LiveValue` as a wire field value. `Null` yields nothing — the
/// Fuaran wire model has no null (an empty number input harvests `null` from
/// the shim), so a null-valued field is omitted from the submit payload rather
/// than fabricated.
let private liveValueToJVal (v: LiveValue) : JVal option =
    match v with
    | LiveValue.Str s -> Some(JStr s)
    | LiveValue.Num n -> Some(JFloat n)
    | LiveValue.Bool b -> Some(JBool b)
    | LiveValue.Null -> None

/// Phase 820 — the form's harvested field values as wire fields, keyed by
/// field id in field-declaration order. The shim harvests EVERY rendered
/// `data-fuaran-field` control on submit (`Local` and non-`Local` alike:
/// checkbox → bool, number/range → number-or-null, everything else its string
/// value; a pair control contributes its first — min/from — input, the one
/// carrying the marker). This projection then keeps only values naming a
/// DECLARED field of this form — the payload is untrusted (G1), so a forged
/// key that names no field contributes nothing — and drops `Null`s (no null on
/// the wire).
let submitFields (form: FormSpec<'Msg>) (values: Map<string, LiveValue>) : (string * JVal) list =
    if resolvesTrueEmpty form.Disabled then
        []
    else
        form.Fields
        |> List.filter (fun f -> not (resolvesTrueEmpty f.Disabled))
        |> List.choose (fun field ->
            Map.tryFind field.Id values
            |> Option.bind liveValueToJVal
            |> Option.map (fun v -> field.Id, v))

let rec private tryFindFormAndField (fieldId: string) (node: Node<'Msg>) : (FormSpec<'Msg> * FormField<'Msg>) option =
    let inChildren () =
        getChildren node.Kind
        |> Option.defaultValue []
        |> List.tryPick (tryFindFormAndField fieldId)

    match node.Kind with
    | NodeKind.Form(form) ->
        match form.Fields |> List.tryFind (fun f -> f.Id = fieldId) with
        | Some field -> Some(form, field)
        | None -> inChildren ()
    | _ -> inChildren ()

/// Find a form field by id anywhere in the tree (an `Action.CommitLocal fieldId`
/// names a form field, not a `Node`, so `findNode` can't resolve it). Walks the
/// addressable node tree; a `Form` node's fields are checked directly.
let rec tryFindFormField (fieldId: string) (node: Node<'Msg>) : FormField<'Msg> option =
    let inChildren () =
        getChildren node.Kind
        |> Option.defaultValue []
        |> List.tryPick (tryFindFormField fieldId)

    match node.Kind with
    | NodeKind.Form(form) ->
        match form.Fields |> List.tryFind (fun f -> f.Id = fieldId) with
        | Some _ as found -> found
        | None -> inChildren ()
    | _ -> inChildren ()

// ─── the form-aware step ──────────────────────────────────────────────────────

/// Step a session with the form buffer-flush protocol layered over `Driver.step`.
/// `validator` is the optional Phase 156 host business-rule validator (declared
/// constraints are always enforced when a validator is present — the trust
/// floor; `None` keeps the strictly-opt-in 152 behaviour).
///
///   • Form `submit` — G1 first (node / event / bounds / `OnSubmit` gate); then,
///     when a validator is present, declared + host validation BEFORE any
///     mutation (invalid → field-error patches, mutation suppressed). On a valid
///     submit, the buffered `Binding.Local` field values flush (each field's
///     `OnCommit`, gated) folded with `OnSubmit` in one atomic step, and the
///     stale field-error attributes clear.
///   • An explicit `Action.CommitLocal fieldId` (an "Apply" click) — flush just
///     that field's buffered value.
///   • Everything else delegates to `Driver.step` unchanged.
let step
    (validator: FormValidation.FormValidator<'Msg> option)
    (session: LiveSession<'Model, 'Msg>)
    (ev: LiveEvent)
    : LiveSession<'Model, 'Msg> * StepOutput =
    let rejected reason =
        // Phase 889 — the form-submit leg has its OWN G1 call, so a denial here
        // never reaches `Driver.step` and would otherwise be the one dispatch
        // denial in the estate that goes unrecorded.
        Driver.recordRejection session.Services ev reason

        session,
        { Patches = []
          Effects = []
          Rejected = Some reason }

    let noChange () =
        session,
        { Patches = []
          Effects = []
          Rejected = None }

    match findNode (NodeId ev.NodeId) session.Tree with
    | Some node ->
        match node.Kind with
        | NodeKind.Form(form) when ev.Event = "submit" ->
            // G1 first — node exists, submit legitimate, payload in bounds, and
            // the resolved `OnSubmit` passes the dispatch policy gate.
            match validate session.Services.CanDispatch session.Tree ev with
            | Error reason -> rejected reason
            | Ok gated ->
                let errors =
                    match validator with
                    | Some host ->
                        let submission: FormValidation.FormSubmission<'Msg> =
                            { FormNodeId = ev.NodeId
                              Form = form
                              Values = ev.Payload }

                        FormValidation.enforceDeclared submission @ host submission
                    | None -> []

                match errors with
                | _ :: _ ->
                    // Invalid — surface the field errors, suppress the mutation.
                    // (`Rejected = None` — a business-validation failure is a
                    // legitimate gated submit, not a G1 boundary breach.)
                    session,
                    { Patches = FormValidation.lower form errors
                      Effects = []
                      Rejected = None }
                | [] ->
                    // Valid — flush the buffered Local fields (gated), then the
                    // form's OnSubmit, in one atomic diff/patch.
                    //
                    // Phase 889 — partition rather than filter: a field whose
                    // `OnCommit` the gate refuses is a DENIAL, and dropping it
                    // silently is exactly the "a denial is recorded, not
                    // dropped" case. The permitted list is byte-identical to the
                    // pre-889 `List.filter`.
                    let permittedFields, refusedFields =
                        commitActions form ev.Payload |> List.partition session.Services.CanDispatch

                    for refused in refusedFields do
                        Driver.recordInvocation
                            session.Services
                            ev
                            (ActionOutcome.Denied("dispatch denied by host policy: " + describeAction refused))
                            refused

                    let fieldActions = permittedFields

                    // Phase 820 — submit-payload semantics: the harvested field
                    // values ride the OnSubmit action. A `Notify` gains them
                    // merged into its payload under a "fields" key (authored
                    // "fields" wins); a `Call` — which has no payload slot —
                    // receives them as its invocation body through the
                    // `InterpretSubmitCall` seam. Field-flush (`OnCommit`)
                    // actions are NOT submit-scoped: they fold body-less,
                    // exactly as before.
                    let fields = submitFields form ev.Payload

                    let submitAction = gated.Action |> Option.map (SubmitPayload.attachToAction fields)

                    let pairs =
                        [ for a in fieldActions -> a, None ]
                        @ [ for a in Option.toList submitAction -> a, Some(SubmitPayload.callBody fields) ]

                    let s2, out = applyResolvedActionsWithSubmitBody session ev.NodeId pairs

                    // Emitted AFTER the fold, one record per dispatched action.
                    // A submit that flushes N buffered fields IS N+1 actions;
                    // the shared `(NodeId, event)` site is what ties them back
                    // to the one gesture.
                    for a in fieldActions do
                        Driver.recordInvocation session.Services ev ActionOutcome.Dispatched a

                    for a in Option.toList submitAction do
                        Driver.recordInvocation session.Services ev ActionOutcome.Dispatched a
                    // Clear stale field-error attributes only when validation is
                    // active (so the non-validating 152 path's patch set is unchanged).
                    let clear =
                        match validator with
                        | Some _ -> FormValidation.lower form []
                        | None -> []

                    s2,
                    { out with
                        Patches = clear @ out.Patches }
        | _ ->
            // An explicit per-field flush? Peek the resolved action (G1-gated);
            // a CommitLocal names a form field whose buffered value the shim put
            // in the payload. Everything else is a normal Driver.step.
            match validate session.Services.CanDispatch session.Tree ev with
            | Ok { Action = Some(Action.CommitLocal fieldId) } ->
                match tryFindFormAndField fieldId session.Tree with
                | Some(form, field) when not (resolvesTrueEmpty form.Disabled || resolvesTrueEmpty field.Disabled) ->
                    match Map.tryFind fieldId ev.Payload |> Option.bind (fieldFlushAction field) with
                    | Some action when session.Services.CanDispatch action ->
                        let result = applyResolvedActions session ev.NodeId [ action ]
                        Driver.recordInvocation session.Services ev ActionOutcome.Dispatched action
                        result
                    | Some action ->
                        // The explicit per-field flush, refused by the gate.
                        Driver.recordInvocation
                            session.Services
                            ev
                            (ActionOutcome.Denied("dispatch denied by host policy: " + describeAction action))
                            action

                        noChange ()
                    | _ -> noChange ()
                | Some _
                | None -> noChange ()
            | _ -> Driver.step session ev
    | None -> Driver.step session ev
