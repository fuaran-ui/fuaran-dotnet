module internal Fuaran.UI.Renderer.RenderControls

#nowarn "67"

open Fuaran.UI.Renderer.ReactBinding
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Renderer.RenderPrimitives

// ─── Control write-back default (Phase 426) ─────────────────────────────────
//
// When a covered control's event handler is omitted (`None` — the declarative /
// AI-authored shape, and the shape every decoded handler-free control takes),
// the renderer writes the changed value back to the control's own value
// binding — but ONLY when that binding is directly a writable store binding:
// `Binding.State(key, _)` ⇒ the (scope-aware) `StateStore`; `Binding.Filter
// name` ⇒ the `FilterStore` (Phase 423). Any other shape (`Static` / `Query` /
// wrapped `Local` / `Format` / …) means no write — the FUARAN069 inert-control
// check warns at validate time. The existing reactive walks
// (`collectStateKeys` / `collectFilterKeys`) then re-render every reader of
// the written slot, closing the declarative loop with zero host code. A
// present closure dispatches exactly as before and never touches a store.
// `Some value` writes the slot; `None` (a cleared choice) clears it, so
// readers fall back to their binding default.

let writeBackTo (ctx: IRenderCtx<'Msg>) (binding: Binding<'T>) (value: obj option) : unit =
    match binding with
    | Binding.State(key, _) ->
        // Scope-aware routing mirrors `Action.SetState` (Phase 266): a guest
        // rendered under `Some scopeId` writes to its own isolated store.
        // Host-reserved keys are refused (Phase 782) — the write-back default is
        // a tree-originated write like any other, and a decoded control binding
        // to `host.<x>` must not become a back door around `Action.SetState`.
        treeStateWrite ctx.Runtime key (fun () ->
            match ctx.Policy.Scope, value with
            | Some scopeId, Some v -> (StateStore.forScope scopeId).Set(key, v)
            | Some scopeId, None -> (StateStore.forScope scopeId).Remove key
            | None, Some v -> StateStore.set key v
            | None, None -> StateStore.remove key)
    | Binding.Filter(name, _) ->
        match value with
        | Some v -> FilterStore.set name v
        | None -> FilterStore.clear name
    | _ -> ()

/// Fuaran-UI Phase 1538 — a `Binding.Local`'s DECLARED commit destination. It
/// routes through `writeBackTo`'s `Binding.State` arm rather than touching the
/// store itself, so the flush inherits everything that path already owes: the
/// Phase 266 scope routing, and the Phase 782 refusal of host-reserved keys. A
/// declared commit target is a tree-originated write like any other, and a
/// decoded document must not reach `host.<x>` through a buffer when it cannot
/// reach it through `Action.SetState`.
///
/// A `Local` that ALSO carries an `onCommit` closure runs both. That pair is a
/// decode refusal, so it can only arise in an in-process tree an author built
/// by hand — where both were written deliberately and silently dropping one
/// would be the surprise.
let private commitLocalTo (ctx: IRenderCtx<'Msg>) (commitTo: string option) (value: obj) : unit =
    match commitTo with
    | Some key -> writeBackTo ctx (Binding.State(key, None): Binding<obj>) (Some value)
    | None -> ()

/// The control write-back dispatch (Phase 426) — THE one, for every client
/// form-field and filter-chip control. A present handler dispatches (the
/// closure wins and no store is touched); an omitted handler writes the typed
/// change back to the control's own value binding through `writeBackTo`, where
/// `None` is the CLEAR (a cleared choice removes the slot rather than storing
/// an empty value).
///
/// Module-level, and that is load-bearing rather than incidental: this body
/// existed three times over — here, as `renderFormField`'s local `handle`, and
/// as `renderFilterSpec`'s eight locals — and the two local copies were
/// unreachable from any test BY CONSTRUCTION, on the path carrying the same
/// hand-built-payload risk with none of the coverage. Every one of those call
/// sites now routes here. Keep it that way: a local re-implementation inside a
/// render function is untestable by construction, and the harness census in
/// `Fuaran.UI.Tests` fails on one reappearing.
let fieldChange
    (ctx: IRenderCtx<'Msg>)
    (onChange: ('v -> Action<'Msg>) option)
    (binding: Binding<'T>)
    (write: obj option)
    (v: 'v)
    : unit =
    match onChange with
    | Some h -> runAction ctx (h v)
    | None -> writeBackTo ctx binding write

/// Change dispatch for the dual-input pair form fields (`FormFieldKind.Range` /
/// `FormFieldKind.DateTimeRange`): either input's change emits the WHOLE pair. A
/// present handler dispatches it (the closure wins); an omitted handler writes
/// the rebuilt pair record back to the field's own value binding.
///
/// The write payload is a plain `obj`, NOT `obj option`, and that is the point:
/// a pair field has no cleared state, so the `None` a caller could otherwise
/// pass is the write-back CLEAR — it would erase the slot instead of storing
/// the new pair. Encoding "always writes" in the signature makes that defect
/// unrepresentable rather than merely fixed at today's call sites. Callers box
/// the pair RECORD (`RangePair` / `DateTimeRangePair`), or the object of the ends
/// it has where one is missing, which `BindingResolver.rangeHeld` and
/// `dateRangeHeld` read back; the `'v` tuple is the shape the `onChange` closure
/// takes. Module-level so the .NET tests can pin the
/// dispatch (precedent: `applyDispatchGate`).
let pairFieldChange
    (ctx: IRenderCtx<'Msg>)
    (onChange: ('v -> Action<'Msg>) option)
    (binding: Binding<'T>)
    (pair: obj)
    (v: 'v)
    : unit =
    fieldChange ctx onChange binding (Some pair) v

/// Phase 1141 — the two per-input change closures a rendered numeric-pair
/// control carries: `(minInput, maxInput)`. Either input emits the whole
/// rebuilt pair, so each closure must land its new value in ITS OWN slot and
/// carry the OTHER slot through from `current` unchanged. That construction is
/// the risk this seam exists to expose: it was previously written out inline at
/// every call site, where a swapped slot or a mis-boxed payload is invisible to
/// every behavioural test the renderer has (the .NET `RenderedElement` is
/// opaque, so a rendered control's handler cannot be extracted and fired).
/// Building the closures here means the harness drives exactly the closure the
/// control carries.
///
/// `'T` is free because the write destination is the caller's binding: a form
/// field passes its own `Binding<RangePair>` value slot, a filter chip passes
/// the auto-bind `Binding.Filter(name, None)` its declarative write has always
/// targeted.
///
/// Phase 3255 (D93) — an end nobody has given (NaN here) is LEFT OUT of what is
/// stored, so a parameter reading it by its `field` is unset and nothing is filtered
/// by a zero the reader never typed. A closure takes two numbers and cannot be told of
/// a missing one: it hears `0` for an end never given, and no emptying, as before.
let rangeInputHandlers
    (ctx: IRenderCtx<'Msg>)
    (onChange: (float * float -> Action<'Msg>) option)
    (binding: Binding<'T>)
    (current: RangePair)
    : (float -> unit) * (float -> unit) =
    let missing = System.Double.IsNaN

    let write (given: float) (pair: RangePair) =
        let stored =
            if missing pair.Min || missing pair.Max then
                box (FieldValue.writeRange pair)
            else
                box pair

        let heard v = if missing v then 0.0 else v

        if onChange.IsNone || not (missing given) then
            pairFieldChange ctx onChange binding stored (heard pair.Min, heard pair.Max)

    (fun v -> write v ({ Min = v; Max = current.Max }: RangePair)),
    (fun v -> write v ({ Min = current.Min; Max = v }: RangePair))

/// Phase 1141 — `rangeInputHandlers` for the date pair: `(fromInput, toInput)`.
/// Phase 725's chip and the form's `DateRange` field are the same shape over
/// `DateTimeRangePair`, so they share one construction. An emptied end is left out of
/// what is stored, as there: the empty text is never written where a date is compared.
let dateRangeInputHandlers
    (ctx: IRenderCtx<'Msg>)
    (onChange: (string * string -> Action<'Msg>) option)
    (binding: Binding<'T>)
    (current: DateTimeRangePair)
    : (string -> unit) * (string -> unit) =
    let write (pair: DateTimeRangePair) =
        let stored =
            if pair.From = "" || pair.To = "" then
                box (FieldValue.writeDateRange pair)
            else
                box pair

        pairFieldChange ctx onChange binding stored (pair.From, pair.To)

    (fun v -> write ({ From = v; To = current.To }: DateTimeRangePair)),
    (fun v -> write ({ From = current.From; To = v }: DateTimeRangePair))

/// The date pair a control's inputs are showing. An input shows nothing for text its
/// `variant` does not take (an instant with a zone, a day in a time control), so such an
/// end is one the reader has not given, and an edit of the other does not write it back.
let private shownDateRange (variant: DateTimeVariant) (held: DateTimeRangePair) : DateTimeRangePair =
    let isInstant (text: string) =
        (Fuaran.UI.HostPrelude.IsoDate.tryInstant text).IsSome

    let isTime (text: string) =
        text.IndexOfAny [| 'Z'; 'z'; '+'; '-' |] < 0 && isInstant ("2000-01-01T" + text)

    let shown (text: string) =
        let taken =
            match variant with
            | DateTimeVariant.Date -> text.Length = 10 && isInstant text
            | DateTimeVariant.Time -> isTime text
            | DateTimeVariant.DateTime -> text.Length > 11 && isInstant text && isTime (text.Substring 11)

        if taken then text else ""

    { From = shown held.From
      To = shown held.To }

// ─── Declared field rules (`FormField.Rule`, Phase 864) ────────────────────
//
// WIRE_FORMAT splits the obligation a declared rule carries by host class.
// This renderer is a RENDERING HOST — it draws the form's submit affordance —
// so it MUST NOT submit while a declared rule is unmet, and MUST make visible
// which field is unmet. It is NOT a security boundary: client enforcement is
// an affordance, and a host that accepts submissions re-checks every declared
// constraint server-side (`Fuaran.UI.ServerDriven.FormValidation` is that
// floor on the server-driven tier).
//
// The work splits between the DOM and this module:
//
//   • `format` / `pattern` / `minLength` / `maxLength` project into the
//     platform's OWN constraint attributes on the control (`type`, `pattern`,
//     `minlength`, `maxlength`) — the same attributes the static/SSR emitter
//     writes, so browser, static projection and native surface agree without a
//     second definition of the rule.
//   • `compare` has NO HTML equivalent, which the specification states out
//     loud. It is emitted as a `data-fuaran-field-compare` DECLARATION so a
//     reader can see it was not silently dropped, and enforced by the submit
//     gate in `renderForm`. **RECORDED KNOWN LIMIT: that attribute is a
//     declaration, not a constraint — no platform machinery reads it.**
//
// `pattern` is deliberately NOT evaluated in F# here. This file is
// Fable-compiled and uses `System.Text.RegularExpressions` nowhere; the
// specification chose HTML `pattern` semantics (ECMA-262 source, implicitly
// anchored to the whole value) precisely so the browser's own check is the one
// definition. Native constraint validation runs BEFORE the `submit` event is
// dispatched at all, so an unmet `pattern` never reaches the gate below — the
// attribute is emitted and the browser enforces it.

[<RequireQualifiedAccess>]
module private FieldRules =

    module Shared = Fuaran.UI.Renderer.FieldRules

    /// The client's value adapter: a harvested `JVal` as the shape a rule reads.
    let private ruleValue (v: JVal) : Shared.RuleValue =
        match v with
        | JStr s -> Shared.RuleValue.Text s
        | JInt i -> Shared.RuleValue.Number(float i)
        | JFloat f -> Shared.RuleValue.Number f
        | JBool b -> Shared.RuleValue.Flag b
        | _ -> Shared.RuleValue.Other

    /// The first unmet slot of one field's declared rule, as its message.
    /// `values` is the form's own submit harvest (`SubmitPayload.harvestFields`
    /// keyed by field id) — the same values the submit would carry, read
    /// exactly as this renderer's own controls read them. `pattern` is left to
    /// the browser (see above), so no pattern predicate is passed.
    let unmet (resolveText: TextSource -> string) (values: Map<string, JVal>) (field: FormField<'Msg>) : string option =
        Shared.unmet None (resolveText >> Some) (fun id -> Map.tryFind id values |> Option.map ruleValue) field

    /// The platform's own constraint attributes for a declared rule.
    /// `withPattern` is false on controls where HTML's `pattern` does not apply
    /// (`<textarea>` has no `pattern` attribute), so the emitter never writes an
    /// attribute the platform ignores.
    let constraintAttrs (withPattern: bool) (rule: FieldRule option) : IReactProperty list =
        match rule with
        | None -> []
        | Some r ->
            [ if withPattern then
                  match r.Pattern with
                  | Some p -> prop.pattern p
                  | None -> ()
              match r.MinLength with
              | Some n -> prop.minLength n
              | None -> ()
              match r.MaxLength with
              | Some n -> prop.maxLength n
              | None -> ()
              // RECORDED KNOWN LIMIT — `compare` has no HTML equivalent, and
              // faking one would imply coverage the platform does not provide.
              // The declaration is emitted so it is visible in the DOM and so
              // the submit gate's decision is inspectable; the gate, not this
              // attribute, is what enforces it.
              match r.Compare with
              | Some c -> prop.custom ("data-fuaran-field-compare", Shared.compareDeclaration c)
              | None -> () ]

    /// Mark / clear the unmet fields in the DOM. `data-fuaran-field-error` is
    /// the SAME marker the server-driven tier's field-error patches use
    /// (`FormValidation.lower`), so a host's existing CSS hook surfaces a
    /// client-gate failure and a server-validation failure identically — no new
    /// class vocabulary, which is parity-locked with the TS renderer. The
    /// `aria-invalid` companion is what makes the unmet field visible to a
    /// screen reader, and the first unmet field is focused so the failure is
    /// visible without any host styling at all.
    let markUnmet (errors: (string * string) list) (allFieldIds: string list) : unit =
#if FABLE_COMPILER
        let errorById = Map.ofList errors

        for fieldId in allFieldIds do
            let el = Browser.Dom.document.getElementById fieldId

            if not (isNull el) then
                match Map.tryFind fieldId errorById with
                | Some message ->
                    el.setAttribute ("data-fuaran-field-error", message)
                    el.setAttribute ("aria-invalid", "true")
                | None ->
                    el.removeAttribute "data-fuaran-field-error"
                    el.removeAttribute "aria-invalid"

        match errors with
        | (firstId, _) :: _ ->
            let el = Browser.Dom.document.getElementById firstId

            if not (isNull el) then
                el.focus ()
        | [] -> ()
#else
        // .NET-side no-op — `Browser.Dom` is meaningless under `dotnet build`
        // (the same posture the tab-focus helper takes).
        ignore errors
        ignore allFieldIds
#endif

let renderButton
    (ctx: IRenderCtx<'Msg>)
    (style: SemanticStyle)
    (spec: ButtonSpec<'Msg>)
    // Phase 951 — the node's a11y projection, emitted on the `<button>` itself.
    (semanticAttrs: (string * string) list)
    : RenderedElement =
    // Phase 2290 — the markup is `ElementPlan.InputPlan.button`, shared with
    // the server. The UNWIRED cue (ruling R1) is this renderer's runtime
    // decoration, applied here and never served: a button whose action reaches
    // Call / Notify / Navigate / SetState / AiTool / Invoke takes the unwired
    // class, and — unless the author's tooltip already speaks — a title naming
    // the substrate it routes through. It helps the operator see which buttons
    // rely on substrate vs pure Elmish; dispatching still works.
    let plan = ElementPlan.InputPlan.button ctx.Sources style spec semanticAttrs

    let decorated =
        match plan with
        | ElementPlan.Plan.Element element when containsUnwiredAction spec.OnClick ->
            let unwiredClass = Css.buttonUnwired (Css.buttonVariant style.Appearance style.Tone)

            let hasTitle =
                element.Props
                |> List.exists (function
                    | ElementPlan.Prop.Attr("title", _) -> true
                    | _ -> false)

            ElementPlan.Plan.Element
                { element with
                    Props =
                        (element.Props
                         |> List.map (function
                             | ElementPlan.Prop.Attr("class", _) -> ElementPlan.Prop.Attr("class", unwiredClass)
                             | p -> p))
                        @ (if hasTitle then
                               []
                           else
                               [ ElementPlan.Prop.Attr(
                                     "title",
                                     "This action routes through the IFuaranRuntime substrate (Action.Call/Notify/Navigate/SetState/AiTool)."
                                 ) ]) }
        | other -> other

    Emit.planWith
        (fun point _ ->
            match point with
            | ElementPlan.Attach.ButtonClick -> [ prop.onClick (fun _ -> runAction ctx spec.OnClick) ]
            | _ -> [])
        decorated

let renderToggle (ctx: IRenderCtx<'Msg>) (spec: ToggleSpec<'Msg>) : RenderedElement =
    let isDisabled =
        spec.Disabled
        |> Option.bind (BindingResolver.tryResolve ctx.Sources)
        |> Option.defaultValue false

    let onChange: IReactProperty list =
        [ prop.onChange (fun (next: bool) ->
              if not isDisabled then
                  match spec.OnChange with
                  | Some onChange -> runAction ctx (onChange next)
                  | None -> writeBackTo ctx spec.Value (Some(box next))) ]

    Emit.planWith
        (fun point _ ->
            match point with
            | ElementPlan.Attach.ToggleChange -> onChange
            | _ -> [])
        (ElementPlan.InputPlan.toggle ctx.Sources spec)

let renderSelect (ctx: IRenderCtx<'Msg>) (spec: SelectSpec<'Msg>) : RenderedElement =
    // Phase 2290 — the markup is `ElementPlan.InputPlan.select`, shared with
    // the server (rulings R2 / R3); this binds the change.
    let onChange: IReactProperty list =
        if spec.Multiple then
            // Phase 291 — `onChange` reads every selected option and fires
            // `OnChangeMulti` with the value list. Phase 426: an omitted
            // handler writes the list back to a writable `Values` binding.
            [ prop.custom (
                  "onChange",
                  System.Func<Browser.Types.Event, unit>(fun (e: Browser.Types.Event) ->
                      let target = e.target :?> Browser.Types.HTMLSelectElement
                      let opts = target.selectedOptions

                      let chosen =
                          [ for i in 0 .. opts.length - 1 -> (opts[i] :?> Browser.Types.HTMLOptionElement).value ]

                      match spec.OnChangeMulti, spec.Values with
                      | Some onChangeMulti, _ -> runAction ctx (onChangeMulti chosen)
                      | None, Some values -> writeBackTo ctx values (Some(box chosen))
                      | None, None -> ())
              ) ]
        else
            [ prop.onChange (fun (v: string) ->
                  // Phase 426: the closure wins; an omitted handler writes the
                  // chosen option back to a writable `Value` binding (a cleared
                  // choice clears the slot).
                  let chosen = if v = "" then None else Some v

                  match spec.OnChange with
                  | Some onChange -> runAction ctx (onChange chosen)
                  | None ->
                      spec.Value
                      |> Option.iter (fun value -> writeBackTo ctx value (chosen |> Option.map box))) ]

    Emit.planWith
        (fun point _ ->
            match point with
            | ElementPlan.Attach.SelectChange -> onChange
            | _ -> [])
        (ElementPlan.InputPlan.select ctx.Sources spec)

let rec renderForm
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (nodeId: string)
    (spec: FormSpec<'Msg>)
    : RenderedElement =
    let formDisabled =
        spec.Disabled
        |> Option.bind (BindingResolver.tryResolve ctx.Sources)
        |> Option.defaultValue false

    let isFieldDisabled (f: FormField<'Msg>) =
        formDisabled
        || (f.Disabled
            |> Option.bind (BindingResolver.tryResolve ctx.Sources)
            |> Option.defaultValue false)

    // Phase 2290 — the markup (fields, submit, the Phase 130 disabled fieldset)
    // is `ElementPlan.InputPlan.form`, shared with the server; this binds the
    // submit handler.
    let onSubmit (e: Browser.Types.Event) : unit =
        e.preventDefault ()

        if formDisabled then
            ()
        else
            // Notify every Local-bound input whose FlushOn =
            // OnSubmit so each buffer drains through its OnCommit
            // BEFORE the form's typed OnSubmit fires. Order matters
            // because the typed OnSubmit may dispatch a network call
            // that reads the just-committed values.
            //
            // Dispatched on THIS form (the event's currentTarget) rather
            // than on the window, so the broadcast reaches this form's own
            // inputs and no longer drains every `OnSubmit` Local input on
            // the page — a search box in a header included.
            LocalBindings.dispatchFormCommit (unbox<Browser.Types.Element> e.currentTarget)
            // Phase 820 — submit-payload semantics: the form's current
            // field values (read exactly as this renderer's own controls
            // read them — see `SubmitPayload.harvestFields`) ride the
            // OnSubmit's `Notify` payloads under a "fields" key. A `Call`
            // has no payload slot on `IFuaranRuntime.Call(endpoint,
            // onResult)` — the client Call substrate is host-owned — so on
            // this tier the submit body reaches only the arms with a
            // payload slot; the server-driven tier delivers the Call body
            // through its `InterpretSubmitCall` seam (SERVER_DRIVEN.md).
            let fields = SubmitPayload.harvestFields ctx.Sources spec.Fields

            // Phase 864 — the declared-rule submit GATE. A rendering host
            // MUST NOT run the form's action while a declared rule is unmet,
            // and MUST make visible which field is unmet. The gate runs over
            // exactly the values the submit would have carried, so what is
            // checked and what would have been sent cannot diverge.
            //
            // The submit button is deliberately NOT disabled: disabling it
            // removes the gesture that reveals WHICH field is unmet, which is
            // the second half of the obligation. Native HTML makes the same
            // choice for its own constraint attributes — and note those run
            // even earlier, before this event is dispatched at all, so an
            // unmet `pattern` / `type` is already blocked by the browser.
            let values = Map.ofList fields

            let unmet =
                spec.Fields
                |> List.choose (fun f ->
                    if isFieldDisabled f then
                        None
                    else
                        FieldRules.unmet (BindingResolver.resolveTextSource ctx.Sources) values f
                        |> Option.map (fun m -> f.Id, m))

            FieldRules.markUnmet unmet [ for f in spec.Fields -> f.Id ]

            match unmet with
            | [] -> runAction ctx (SubmitPayload.attachToAction fields spec.OnSubmit)
            | _ -> ()

    Emit.planWith
        (fun point _ ->
            match point with
            | ElementPlan.Attach.FormSubmit -> [ prop.onSubmit onSubmit ]
            | _ -> [])
        (ElementPlan.InputPlan.form
            (planContext renderChild ctx nodeId)
            spec
            [ for field in spec.Fields -> ElementPlan.Plan.Host(renderFormField ctx formDisabled field) ])

/// Phase 2290 — the handlers a segmented control binds (`InputPlan.segmentedChoice`):
/// a click per option, the WAI-ARIA radiogroup keyboard walk (arrows cycle
/// with wrap-around, Home / End), and the vertical radios' change.
/// `handleChange` is a side-effecting change handler (Phase 423), not an
/// `Action` factory: the form-field caller dispatches through `runAction`,
/// a declarative chip writes the FilterStore.
and private segmentAttach
    (ctx: IRenderCtx<'Msg>)
    (options: Binding<SelectOption list>)
    (value: Binding<string>)
    (handleChange: string option -> unit)
    : Emit.Attach =
    let opts = BindingResolver.resolveOptions ctx.Sources options

    let activeIndex =
        BindingResolver.tryResolveScalarText ctx.Sources value
        |> Option.bind (fun s -> if System.String.IsNullOrEmpty s then None else Some s)
        |> Option.bind (fun v -> opts |> List.tryFindIndex (fun o -> o.Value = v))
        |> Option.defaultValue -1

    let cycle (delta: int) : unit =
        if not (List.isEmpty opts) then
            let count = List.length opts

            let nextIndex =
                // No selection yet — entering with ArrowRight picks the first,
                // ArrowLeft the last; otherwise wrap-around both ways.
                if activeIndex < 0 then
                    (if delta > 0 then 0 else count - 1)
                else
                    ((activeIndex + delta) % count + count) % count

            handleChange (Some (List.item nextIndex opts).Value)

    let onKeyDown (e: Browser.Types.KeyboardEvent) : unit =
        match e.key with
        | "ArrowRight"
        | "ArrowDown" ->
            e.preventDefault ()
            cycle 1
        | "ArrowLeft"
        | "ArrowUp" ->
            e.preventDefault ()
            cycle -1
        | "Home" ->
            e.preventDefault ()

            opts
            |> List.tryHead
            |> Option.iter (fun first -> handleChange (Some first.Value))
        | "End" ->
            e.preventDefault ()
            opts |> List.tryLast |> Option.iter (fun last -> handleChange (Some last.Value))
        | _ -> ()

    fun point key ->
        match point with
        | ElementPlan.Attach.SegmentSelect -> [ prop.onClick (fun _ -> handleChange (Some key)) ]
        | ElementPlan.Attach.SegmentKeyDown -> [ prop.onKeyDown onKeyDown ]
        | ElementPlan.Attach.SegmentRadio ->
            [ prop.onChange (fun (checked': bool) ->
                  if checked' then
                      handleChange (Some key)) ]
        | _ -> []

/// Phase 2290 — the change handlers a planned form-field control binds
/// (`InputPlan.fieldControl`). Phase 426 — a `Some` handler dispatches (the
/// closure wins); a `None` handler writes the typed change back to the field's
/// own value binding (see `writeBackTo`), a cleared choice clearing the slot.
/// Phase 596 — an absent value slot is the auto-bind form, the binding the
/// decoder used to synthesise. Phase 1141 — the module-level `fieldChange` and
/// the pair seams, never a local copy.
and private fieldAttach (ctx: IRenderCtx<'Msg>) (field: FormField<'Msg>) : Emit.Attach =
    let onChange (handler: IReactProperty) : Emit.Attach =
        fun point _ ->
            if point = ElementPlan.Attach.FieldChange then
                [ handler ]
            else
                []

    let auto (value: 'T) : Binding<'T> = Binding.State(field.Id, Some value)

    match field.Kind with
    | FormFieldKind.Text(FieldView.Text value, FieldView.OnText handler)
    | FormFieldKind.TextArea(FieldView.Text value, FieldView.OnText handler, _)
    | FormFieldKind.Color(FieldView.OnText handler, FieldView.Text value) ->
        let value =
            value
            |> Option.defaultValue (
                match field.Kind with
                | FormFieldKind.Color _ -> auto Fuaran.UI.Defaults.ControlValueDefaults.color
                | _ -> auto Fuaran.UI.Defaults.ControlValueDefaults.text
            )

        onChange (prop.onChange (fun (v: string) -> fieldChange ctx handler value (Some(box v)) v))
    | FormFieldKind.Number(FieldView.Number value, FieldView.OnNumber handler)
    | FormFieldKind.RangedNumber(FieldView.Number value, FieldView.OnNumber handler, _, _, _)
    | FormFieldKind.Slider(_, _, FieldView.OnNumber handler, _, _, FieldView.Number value) ->
        let value =
            value
            |> Option.defaultValue (auto Fuaran.UI.Defaults.ControlValueDefaults.number)

        onChange (prop.onChange (fun (v: float) -> fieldChange ctx handler value (Some(box v)) v))
    | FormFieldKind.Checkbox(FieldView.Bool value, FieldView.OnBool handler)
    | FormFieldKind.Toggle(FieldView.Bool value, FieldView.OnBool handler) ->
        let value =
            value
            |> Option.defaultValue (auto Fuaran.UI.Defaults.ControlValueDefaults.checkbox)

        onChange (prop.onChange (fun (b: bool) -> fieldChange ctx handler value (Some(box b)) b))
    | FormFieldKind.Choice(_, FieldView.Text value, FieldView.OnChoice handler) ->
        let value =
            value
            |> Option.defaultValue (Binding.State(field.Id, Fuaran.UI.Defaults.ControlValueDefaults.choice))

        onChange (
            prop.onChange (fun (v: string) ->
                let chosen = if v = "" then None else Some v
                fieldChange ctx handler value (chosen |> Option.map box) chosen)
        )
    | FormFieldKind.DateTime(FieldView.Text value, FieldView.OnChoice handler, _, _, _, _) ->
        let value =
            value
            |> Option.defaultValue (auto Fuaran.UI.Defaults.ControlValueDefaults.dateTime)

        // The Date onChange takes `string option` since the swap — an input
        // change always carries a value; the store write-back keeps the raw string.
        onChange (prop.onChange (fun (v: string) -> fieldChange ctx handler value (Some(box v)) (Some v)))
    | FormFieldKind.Range(FieldView.Range value, FieldView.OnRange handler, _, _, _) ->
        let value = value |> Option.defaultValue (Binding.State(field.Id, None))

        let onMin, onMax =
            rangeInputHandlers ctx handler value (BindingResolver.rangeHeld ctx.Sources value)

        fun point key ->
            match point, key with
            | ElementPlan.Attach.FieldChange, "min" -> [ prop.onNumberOrEmpty onMin ]
            | ElementPlan.Attach.FieldChange, "max" -> [ prop.onNumberOrEmpty onMax ]
            | _ -> []
    | FormFieldKind.DateTimeRange(FieldView.DateRange value, FieldView.OnDateRange handler, variant, _, _, _) ->
        let value = value |> Option.defaultValue (Binding.State(field.Id, None))

        let onFrom, onTo =
            BindingResolver.dateRangeHeld ctx.Sources value
            |> shownDateRange variant
            |> dateRangeInputHandlers ctx handler value

        fun point key ->
            match point, key with
            | ElementPlan.Attach.FieldChange, "min" -> [ prop.onChange onFrom ]
            | ElementPlan.Attach.FieldChange, "max" -> [ prop.onChange onTo ]
            | _ -> []
    | FormFieldKind.SegmentedChoice(options, FieldView.Text value, FieldView.OnChoice handler, _) ->
        let value =
            value
            |> Option.defaultValue (Binding.State(field.Id, Fuaran.UI.Defaults.ControlValueDefaults.choice))

        segmentAttach ctx options value (fun chosen -> fieldChange ctx handler value (chosen |> Option.map box) chosen)
    // The widget kinds render their own component and bind nothing here.
    | _ -> fun _ _ -> []

/// One `Form` field. Phase 2290 — the label, the help and every plain
/// control are `ElementPlan.InputPlan` (rulings R4 / R5 / R15 / R16), shared
/// with the server. The WIDGET controls are this renderer's by nature: a
/// stateful component in place of the plan's no-script floor — the
/// `Binding.Local` buffers, the combobox, the rating and the token field.
and private renderFormField (ctx: IRenderCtx<'Msg>) (formDisabled: bool) (field: FormField<'Msg>) : RenderedElement =
    let labelText = BindingResolver.resolveTextSource ctx.Sources field.Label
    let (NodeId fieldNodeId) = NodeId field.Id

    let effectiveDisabled =
        formDisabled
        || (field.Disabled
            |> Option.bind (BindingResolver.tryResolve ctx.Sources)
            |> Option.defaultValue false)

    let control =
        match field.Kind with
        | FormFieldKind.Text(FieldView.Text(Some(Binding.Local(flushOn,
                                                               format,
                                                               initialFrom,
                                                               onCommit,
                                                               parse,
                                                               _,
                                                               commitTo))),
                             _) ->
            // Phase 864 RECORDED KNOWN LIMIT — `localTextInput` carries no
            // attribute-passthrough slot, so a declared rule's constraint
            // ATTRIBUTES are not projected onto this control: `format` /
            // `minLength` / `maxLength` lose per-keystroke enforcement but are
            // still gated at submit; `pattern` is enforced only by the
            // server-side re-check. Closing it needs an attribute slot on
            // `localTextInput`.
            LocalBindings.localTextInput
                {| nodeId = fieldNodeId
                   fieldId = field.Id
                   className = "fuaran-form-input"
                   inputType = Fuaran.UI.Renderer.FieldRules.textInputType field.Rule
                   required = field.Required
                   disabled = effectiveDisabled
                   externalValue =
                    BindingResolver.tryResolveScalarText ctx.Sources initialFrom
                    |> Option.defaultValue ""
                   flushOn = flushOn
                   formatter = format
                   parser = parse
                   commit =
                    fun (parsed: string) ->
                        if not effectiveDisabled then
                            // An absent onCommit commits nothing THROUGH THE
                            // CLOSURE — `commitTo` is the wire-carried alternative
                            // (Fuaran-UI Phase 1538).
                            onCommit
                            |> Option.iter (fun oc -> runAction ctx (unbox<Action<'Msg>> (oc parsed)))

                            commitLocalTo ctx commitTo (box parsed) |}
        | FormFieldKind.Number(FieldView.Number(Some(Binding.Local(flushOn,
                                                                   format,
                                                                   initialFrom,
                                                                   onCommit,
                                                                   parse,
                                                                   _,
                                                                   commitTo))),
                               _)
        | FormFieldKind.RangedNumber(FieldView.Number(Some(Binding.Local(flushOn,
                                                                         format,
                                                                         initialFrom,
                                                                         onCommit,
                                                                         parse,
                                                                         _,
                                                                         commitTo))),
                                     _,
                                     _,
                                     _,
                                     _) ->
            // `type=text` + `inputMode=numeric`, so the consumer-side formatter
            // (thousands separators etc.) survives.
            let constraints: NumberFieldConstraints =
                match field.Kind with
                | FormFieldKind.RangedNumber(_, _, min, max, step) -> { Min = min; Max = max; Step = step }
                | _ -> Fuaran.UI.Defaults.numberFieldConstraints

            LocalBindings.localNumberInput
                {| nodeId = fieldNodeId
                   fieldId = field.Id
                   className = "fuaran-form-input"
                   required = field.Required
                   disabled = effectiveDisabled
                   externalValue =
                    BindingResolver.tryResolveFieldValue FieldValue.decodeNumber ctx.Sources initialFrom
                    |> Option.defaultValue 0.0
                   flushOn = flushOn
                   formatter = format
                   parser = parse
                   commit =
                    fun (parsed: float) ->
                        if not effectiveDisabled then
                            onCommit
                            |> Option.iter (fun oc -> runAction ctx (unbox<Action<'Msg>> (oc parsed)))

                            commitLocalTo ctx commitTo (box parsed)
                   constraints = constraints |}
        // Phase 1113 — the full WAI-ARIA combobox, in `ComboboxControl`.
        | FormFieldKind.Combobox(allowFreeText, FieldView.OnChoice onChange, options, FieldView.Text value) ->
            let value =
                value
                |> Option.defaultValue (Binding.State(field.Id, Fuaran.UI.Defaults.ControlValueDefaults.combobox))

            ComboboxControl.combobox
                {| fieldId = field.Id
                   className = Css.Class.FormFieldControlComboboxInput
                   listClassName = "fuaran-combobox-list"
                   required = field.Required
                   disabled = effectiveDisabled
                   allowFreeText = allowFreeText
                   placeholder = ""
                   options = BindingResolver.resolveOptions ctx.Sources options
                   textOf = BindingResolver.resolveTextSource ctx.Sources
                   committed =
                    BindingResolver.tryResolveScalarText ctx.Sources value
                    |> Option.bind (fun s -> if System.String.IsNullOrEmpty s then None else Some s)
                   commit =
                    fun chosen ->
                        if not effectiveDisabled then
                            fieldChange ctx onChange value (chosen |> Option.map box) chosen |}
        // Phase 1130 — the star scale, in `RatingControl` (slider when it can
        // be written, img when it cannot).
        | FormFieldKind.Rating(allowHalf, max, FieldView.OnNumber onChange, FieldView.Number value) ->
            let value =
                value
                |> Option.defaultValue (Binding.State(field.Id, Some Fuaran.UI.Defaults.ControlValueDefaults.rating))

            RatingControl.rating
                {| fieldId = field.Id
                   className = "fuaran-form-field-control"
                   max = max
                   allowHalf = allowHalf
                   interactive = onChange.IsSome || Fuaran.UI.BindingWalk.isWriteBackTarget value
                   disabled = effectiveDisabled
                   label = labelText
                   value =
                    BindingResolver.tryResolveFieldValue FieldValue.decodeNumber ctx.Sources value
                    |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.rating
                   commit =
                    fun (v: float) ->
                        if not effectiveDisabled then
                            fieldChange ctx onChange value (Some(box v)) v |}
        // Phase 1121 — the multi-token input, in `TokensControl`. `None` and
        // `Some []` suggestions stay apart: combobox ARIA only where a source
        // was DECLARED.
        | FormFieldKind.Tokens(allowFreeText, FieldView.OnTokens onChange, suggestions, FieldView.Tokens value) ->
            let value =
                value
                |> Option.defaultValue (Binding.State(field.Id, Some Fuaran.UI.Defaults.ControlValueDefaults.tokens))

            TokensControl.tokens
                {| fieldId = field.Id
                   className = Css.Class.FormFieldControlTokensInput
                   listClassName = "fuaran-tokens-suggestions"
                   required = field.Required
                   disabled = effectiveDisabled
                   allowFreeText = allowFreeText
                   placeholder = ""
                   suggestions = suggestions |> Option.map (BindingResolver.resolveOptions ctx.Sources)
                   textOf = BindingResolver.resolveTextSource ctx.Sources
                   tokens =
                    BindingResolver.tryResolveFieldValue FieldValue.decodeTokens ctx.Sources value
                    |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.tokens
                   commit =
                    fun next ->
                        if not effectiveDisabled then
                            fieldChange ctx onChange value (Some(box next)) next |}
        // Phase 2755 — the curve input, in `CurveControl`. The value is written
        // back as an `obj list` of two-element `obj list`s (the store's own
        // array lowering, on both pipelines), which
        // the store's one lift (`jvalOfResolved`) reads as the wire's own knot
        // list, so a pipeline's knot parameter and this control read one value.
        | FormFieldKind.Curve(method, FieldView.OnKnots onChange, value, xs, ys) ->
            let seeded = Fuaran.UI.Defaults.ControlValueDefaults.curve xs ys

            let value =
                value
                |> Option.defaultValue (Binding.State(field.Id, Some(FieldValue.encodeKnots seeded)))

            CurveControl.curve
                {| fieldId = field.Id
                   className = "fuaran-form-field-control"
                   label = labelText
                   method = method
                   xs = xs
                   ys = ys
                   knots =
                    BindingResolver.tryResolveKnots ctx.Sources value
                    |> Option.defaultValue seeded
                    |> Fuaran.UI.Renderer.CurveModel.shown xs ys
                   interactive = onChange.IsSome || Fuaran.UI.BindingWalk.isWriteBackTarget value
                   disabled = effectiveDisabled
                   commit =
                    fun next ->
                        if not effectiveDisabled then
                            let stored = next |> List.map (fun (x, y) -> box [ box x; box y ])
                            fieldChange ctx onChange value (Some(box stored)) next |}
        | _ ->
            let attach =
                if effectiveDisabled then
                    (fun _ _ -> [])
                else
                    fieldAttach ctx field

            Emit.planWith attach (ElementPlan.InputPlan.fieldControl ctx.Sources field)

    Emit.plan (ElementPlan.InputPlan.formField ctx.Sources field (ElementPlan.Plan.Host control))

/// Phase 2290 — the change handlers a planned filter-chip control binds
/// (`InputPlan.filterControl`). Phase 423 — a chip whose `onChange` is `None`
/// writes its typed value to `$filters.<name>` (`filterWriteBinding`); a
/// `Some` closure dispatches. The READ comes from the chip's own slot, the
/// declarative WRITE always goes to `$filters.<name>` — routing it through the
/// resolved binding instead would change chip semantics for every control
/// kind, a language decision out of scope here.
and private filterAttach (ctx: IRenderCtx<'Msg>) (spec: FilterSpec<'Msg>) : Emit.Attach =
    let dest: Binding<obj> = Binding.Filter(spec.Name, None)

    let onChange (handler: IReactProperty) : Emit.Attach =
        fun point _ ->
            if point = ElementPlan.Attach.FieldChange then
                [ handler ]
            else
                []

    let auto (binding: Binding<'T> option) : Binding<'T> =
        binding |> Option.defaultValue (Binding.Filter(spec.Name, None))

    match spec.Kind with
    | FormFieldKind.Text(_, FieldView.OnText handler)
    | FormFieldKind.TextArea(_, FieldView.OnText handler, _)
    | FormFieldKind.Color(FieldView.OnText handler, _) ->
        onChange (prop.onChange (fun (v: string) -> fieldChange ctx handler dest (Some(box v)) v))
    | FormFieldKind.Number(_, FieldView.OnNumber handler)
    | FormFieldKind.RangedNumber(_, FieldView.OnNumber handler, _, _, _)
    | FormFieldKind.Slider(_, _, FieldView.OnNumber handler, _, _, _) ->
        onChange (prop.onChange (fun (v: float) -> fieldChange ctx handler dest (Some(box v)) v))
    | FormFieldKind.Checkbox(_, FieldView.OnBool handler)
    | FormFieldKind.Toggle(_, FieldView.OnBool handler) ->
        onChange (prop.onChange (fun (v: bool) -> fieldChange ctx handler dest (Some(box v)) v))
    | FormFieldKind.DateTime(_, FieldView.OnChoice handler, _, _, _, _) ->
        onChange (prop.onChange (fun (v: string) -> fieldChange ctx handler dest (Some(box v)) (Some v)))
    | FormFieldKind.Choice(_, _, FieldView.OnChoice handler) ->
        onChange (
            prop.onChange (fun (v: string) ->
                let chosen = if v = "" then None else Some v
                fieldChange ctx handler dest (chosen |> Option.map box) chosen)
        )
    | FormFieldKind.Range(FieldView.Range value, FieldView.OnRange handler, _, _, _) ->
        let onMin, onMax =
            rangeInputHandlers ctx handler dest (BindingResolver.rangeHeld ctx.Sources (auto value))

        fun point key ->
            match point, key with
            | ElementPlan.Attach.FieldChange, "min" -> [ prop.onNumberOrEmpty onMin ]
            | ElementPlan.Attach.FieldChange, "max" -> [ prop.onNumberOrEmpty onMax ]
            | _ -> []
    | FormFieldKind.DateTimeRange(FieldView.DateRange value, FieldView.OnDateRange handler, variant, _, _, _) ->
        let onFrom, onTo =
            BindingResolver.dateRangeHeld ctx.Sources (auto value)
            |> shownDateRange variant
            |> dateRangeInputHandlers ctx handler dest

        fun point key ->
            match point, key with
            | ElementPlan.Attach.FieldChange, "min" -> [ prop.onChange onFrom ]
            | ElementPlan.Attach.FieldChange, "max" -> [ prop.onChange onTo ]
            | _ -> []
    | FormFieldKind.SegmentedChoice(options, FieldView.Text value, FieldView.OnChoice handler, _) ->
        segmentAttach ctx options (auto value) (fun chosen ->
            fieldChange ctx handler dest (chosen |> Option.map box) chosen)
    | _ -> fun _ _ -> []

/// One `Filters` chip. Phase 2290 — the chip and every plain control are
/// `ElementPlan.InputPlan` (rulings R7 / R8 / R9), shared with the server;
/// the combobox, rating and token chips are this renderer's components by
/// nature, writing through `$filters.<name>` like every declarative chip.
and private renderFilterSpec (ctx: IRenderCtx<'Msg>) (spec: FilterSpec<'Msg>) : RenderedElement =
    let labelText = BindingResolver.resolveTextSource ctx.Sources spec.Label
    let dest: Binding<obj> = Binding.Filter(spec.Name, None)

    let isDisabled =
        spec.Disabled
        |> Option.bind (BindingResolver.tryResolve ctx.Sources)
        |> Option.defaultValue false

    let auto (binding: Binding<'T> option) : Binding<'T> =
        binding |> Option.defaultValue (Binding.Filter(spec.Name, None))

    let control =
        match spec.Kind with
        | FormFieldKind.Combobox(allowFreeText, FieldView.OnChoice onChange, options, FieldView.Text value) ->
            ComboboxControl.combobox
                {| fieldId = spec.Name + "-filter"
                   className = Css.Class.FilterInputComboboxInput
                   listClassName = "fuaran-combobox-list"
                   required = false
                   disabled = isDisabled
                   allowFreeText = allowFreeText
                   placeholder = labelText
                   options = BindingResolver.resolveOptions ctx.Sources options
                   textOf = BindingResolver.resolveTextSource ctx.Sources
                   committed =
                    BindingResolver.tryResolveScalarText ctx.Sources (auto value)
                    |> Option.bind (fun s -> if System.String.IsNullOrEmpty s then None else Some s)
                   commit =
                    fun chosen ->
                        if not isDisabled then
                            fieldChange ctx onChange dest (chosen |> Option.map box) chosen |}
        | FormFieldKind.Rating(allowHalf, max, FieldView.OnNumber onChange, FieldView.Number value) ->
            RatingControl.rating
                {| fieldId = spec.Name
                   className = "fuaran-filter-control"
                   max = max
                   allowHalf = allowHalf
                   // A chip's declarative write always has somewhere to go.
                   interactive = true
                   disabled = isDisabled
                   label = labelText
                   value =
                    BindingResolver.tryResolveFieldValue FieldValue.decodeNumber ctx.Sources (auto value)
                    |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.rating
                   commit =
                    fun (v: float) ->
                        if not isDisabled then
                            fieldChange ctx onChange dest (Some(box v)) v |}
        | FormFieldKind.Tokens(allowFreeText, FieldView.OnTokens onChange, suggestions, FieldView.Tokens value) ->
            TokensControl.tokens
                {| fieldId = spec.Name
                   className = "fuaran-filter-control fuaran-tokens-input"
                   listClassName = "fuaran-tokens-suggestions"
                   required = false
                   disabled = isDisabled
                   allowFreeText = allowFreeText
                   placeholder = ""
                   suggestions = suggestions |> Option.map (BindingResolver.resolveOptions ctx.Sources)
                   textOf = BindingResolver.resolveTextSource ctx.Sources
                   tokens =
                    BindingResolver.tryResolveFieldValue FieldValue.decodeTokens ctx.Sources (auto value)
                    |> Option.defaultValue Fuaran.UI.Defaults.ControlValueDefaults.tokens
                   commit =
                    fun next ->
                        if not isDisabled then
                            fieldChange ctx onChange dest (Some(box next)) next |}
        | FormFieldKind.Curve(method, FieldView.OnKnots onChange, value, xs, ys) ->
            CurveControl.curve
                {| fieldId = spec.Name
                   className = "fuaran-filter-control"
                   label = labelText
                   method = method
                   xs = xs
                   ys = ys
                   knots =
                    BindingResolver.tryResolveKnots ctx.Sources (auto value)
                    |> Option.defaultValue (Fuaran.UI.Defaults.ControlValueDefaults.curve xs ys)
                    |> Fuaran.UI.Renderer.CurveModel.shown xs ys
                   // A chip's declarative write always has somewhere to go.
                   interactive = true
                   disabled = isDisabled
                   commit =
                    fun next ->
                        if not isDisabled then
                            let stored = next |> List.map (fun (x, y) -> box [ box x; box y ])
                            fieldChange ctx onChange dest (Some(box stored)) next |}
        | _ ->
            let attach =
                if isDisabled then
                    (fun _ _ -> [])
                else
                    filterAttach ctx spec

            Emit.planWith attach (ElementPlan.InputPlan.filterControl ctx.Sources spec)

    Emit.plan (ElementPlan.InputPlan.filter ctx.Sources spec (ElementPlan.Plan.Host control))

and renderFilters (ctx: IRenderCtx<'Msg>) (specs: FilterSpec<'Msg> list) : RenderedElement =
    Emit.plan (ElementPlan.InputPlan.filters [ for spec in specs -> ElementPlan.Plan.Host(renderFilterSpec ctx spec) ])

let renderFileUpload
    (ctx: IRenderCtx<'Msg>)
    // Phase 1117 — the node's own id, taken from the dispatch rather than from
    // `ctx.CurrentNodeId`: that field is populated only when an action sink is
    // wired, and the upload's reserved state slot is keyed by the node on every
    // host. A slot keyed by `""` on an unrecorded host would collide across
    // every upload in the tree.
    (nodeId: string)
    (spec: FileUploadSpec<'Msg>)
    : RenderedElement =
    // Phase 2290 — the label, the input and its attributes are
    // `ElementPlan.InputPlan` (ruling R13), shared with the server; this binds
    // the selection.
    let onSelect (files: Browser.Types.File list) : unit =
        let selections: FileSelection list =
            // Phase 136: carry an opaque `FileRef` per selection. `Ref.Id` is an
            // index-qualified stable token (the only part that ever serialises);
            // `Ref.Handle` boxes the actual browser `File` so
            // `Action.ReadFileBody` can read the blob without the consumer
            // touching `FileReader`.
            files
            |> List.mapi (fun i f ->
                { Name = f.name
                  Size = int64 f.size
                  MimeType = f.``type``
                  Ref =
                    { Id = sprintf "%d:%s" i f.name
                      Handle = Some(box f) } })

        // Phase 1548 — the declared ceilings, applied at SELECTION time. A
        // selection outside a declared ceiling is REFUSED and REPORTED, and no
        // `onSelect` runs — never TRUNCATED: silently uploading a subset of the
        // set the reader chose is a failure with no symptom. `maxBytes` is per
        // file, the quantity the G1 gate measures on the `file-read` route.
        // Reported through `Warn` because this control has no failure channel
        // of its own; inventing one would be a wire change.
        let tooMany =
            match spec.MaxFiles with
            | Some limit when List.length selections > limit -> Some(sprintf "maxFiles of %d" limit)
            | _ -> None

        let tooLarge =
            match spec.MaxBytes with
            | Some limit when selections |> List.exists (fun s -> s.Size > int64 limit) ->
                Some(sprintf "maxBytes of %d" limit)
            | _ -> None

        match tooMany |> Option.orElse tooLarge with
        | Some breached ->
            ctx.Runtime.Warn(
                sprintf
                    "FileUpload '%s': the selection is outside this control's declared %s, so it was refused. Nothing was read and no handler ran."
                    nodeId
                    breached
            )
        | None ->
            // `OnSelect` is optional since the swap — an absent handler means
            // no dispatch.
            spec.OnSelect
            |> Option.iter (fun onSelect -> runAction ctx (onSelect selections))

    let attach: Emit.Attach =
        fun point _ ->
            match point with
            // The `File list` overload pulls the files off `e.target.files`.
            | ElementPlan.Attach.FileSelect -> [ prop.onChange onSelect ]
            | _ -> []

    // Phase 1115 — the ingress gestures. Neither declared renders the plain
    // picker; either hands the same children to `FileUploadDrop`, which wraps
    // them in the drag / paste affordance (a stateful component, by nature)
    // without redefining the control.
    let control =
        if spec.DropTarget || spec.AcceptPaste then
            FileUploadDrop.dropZone
                {| className = Css.Class.FileUpload
                   dropTarget = spec.DropTarget
                   acceptPaste = spec.AcceptPaste
                   accept = spec.Accept
                   multiple = spec.Multiple
                   children =
                    ElementPlan.InputPlan.fileUploadChildren ctx.Sources spec
                    |> List.map (Emit.planWith attach) |}
        else
            Emit.planWith attach (ElementPlan.InputPlan.fileUpload ctx.Sources spec)

    // Phase 1117 — the streaming leg. No declared destination pays nothing; a
    // declared one wraps the control in the shell that owns the transfer and
    // its status line (by nature). `OnSelect` above is untouched: "the reader
    // chose these files" and "those files now exist at a destination" are two
    // facts about one gesture.
    match spec.Destination with
    | None -> control
    | Some destination ->
        UploadStream.streamShell
            {| destination = destination
               nodeId = nodeId
               sink = ctx.UploadSink
               gate = fun () -> ctx.Runtime.CanDispatch(Runtime.ActionDescriptor.Upload destination)
               warn = ctx.Runtime.Warn
               setState = fun key value -> ctx.Runtime.SetState(key, value)
               children = [ control ] |}

// ─── Visualisations ────────────────────────────────────────────────────────
