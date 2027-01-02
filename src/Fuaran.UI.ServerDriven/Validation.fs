module Fuaran.UI.ServerDriven.Validation

open Fuaran.UI.Types
open Fuaran.UI.Ops.Introspect

// ============================================================================
//  G1 — the inbound trust boundary (Phase 152, Track C). NON-NEGOTIABLE.
//
//  The browser shim sends *raw* `(nodeId, event, payload)`. The server-driven
//  runtime must NOT trust any of it: a forged / stale `nodeId`, an event that
//  doesn't belong to the node's `NodeKind`, an out-of-range payload, or an
//  action the host policy forbids are all attack surface — and the app classes
//  that most want a server-driven tier (business / regulated / multi-tenant)
//  are exactly the ones an authorization-bypass or injection breaks.
//
//  This module is the default-deny gate (FGP 3) applied to the inbound path —
//  the server-side mirror of the client `runAction` dispatch gate (the
//  `CanDispatch` consultation that today runs only in the renderer). It is a
//  **pure, Fable-clean** function of `(tree, event)` → `Result`, so it is fully
//  unit-testable headlessly and carries no transport / renderer dependency.
//
//  Six checks, in order (first failure wins, default-deny):
//    (a) the `nodeId` exists in the CURRENT server-side tree (`findNode`);
//    (b) the node is CURRENTLY SHOWN in the tree under the session's state
//        (`visible` not `false`, not inside a closed disclosure or modal,
//        inactive tab or stepper step, untaken switch branch, or unexpanded
//        fragment declaration);
//    (c) the control is ENABLED under the session's state (`disabled` not
//        `true` on any kind carrying a `disabled` slot, and not targeting a
//        disabled tab header);
//    (d) the `event` is legitimate for the node's `NodeKind`
//        (`legitimateEvents`) — a Button accepts a click, a Select a change;
//    (e) the `payload` is in-bounds for the node (`boundsCheck`) — a Select's
//        value must be one of its statically-resolved options;
//    (f) the resolved `Action<'Msg>` passes the host **dispatch policy gate**
//        (`canDispatch`, injected — the host maps `Action` → its renderer
//        `ActionDescriptor` → `IFuaranRuntime.CanDispatch`, so this core stays
//        renderer-free).
//
//  Output on success: the resolved target `Node` + the resolved `Action<'Msg>`
//  (the author's typed handler applied to the validated payload), ready for the
//  driver to interpret. A legitimate event that resolves to no action (e.g. a
//  not-yet-server-resolvable file-select) succeeds with `Action = None` — the
//  driver no-ops it.
// ============================================================================

/// A single payload value off the wire — the closure-free, portable subset the
/// shim sends (`{ "value": "x" }` / `{ "checked": true }` / `{ "index": 2 }`).
/// The transport backend (Track D) parses inbound JSON into this; keeping it a
/// small DU (not an obj-erased carrier) makes the bounds checks precise + Fable-clean.
[<RequireQualifiedAccess>]
type LiveValue =
    | Str of string
    | Num of float
    | Bool of bool
    | Null

/// A raw inbound event from the browser shim. **UNTRUSTED** until `validate`
/// returns `Ok`.
type LiveEvent =
    { ConnId: string
      NodeId: string
      Event: string
      Payload: Map<string, LiveValue>
      LastSeq: int }

/// Why the trust boundary rejected an inbound event. Every reject path produces
/// one of these — the driver turns it into a structured error patch + an audit
/// event, never a state mutation.
[<RequireQualifiedAccess>]
type RejectReason =
    /// (a) No node with this id in the current server-side tree (stale or forged).
    | UnknownNode of nodeId: string
    /// (b)/(c) The node exists in the server tree, but is not currently shown
    /// (for example `visible` resolves to `false`, or it sits inside a closed
    /// disclosure or modal, an inactive tab or stepper step, an untaken switch
    /// branch, or an unexpanded fragment declaration) or is disabled against
    /// the session's current state (Phase 3354). `detail` names the condition
    /// and, where relevant, the author-declared enclosing node id — never
    /// client-supplied payload values.
    | NodeUnavailable of nodeId: string * detail: string
    /// (d) The event is not one the node's kind accepts.
    | IllegitimateEvent of nodeId: string * event: string * kind: string
    /// (c) The payload is out of the node's value space. `detail` says WHICH
    /// bound was missed, never the submitted value — see the redaction note on
    /// `describe`.
    | PayloadOutOfBounds of nodeId: string * detail: string
    /// (d) The resolved action was denied by the host dispatch policy gate.
    | DispatchDenied of nodeId: string * action: string
    /// (c) The event would read an upload's BODY into the message loop on a
    /// control that declares a streaming `destination` (Phase 1117). The
    /// destination NAME is carried — it is author-declared vocabulary, grade B,
    /// and it is what makes the line diagnosable; nothing the reader chose is
    /// in it.
    | BodyReadRefused of nodeId: string * destination: string
    /// (c) The event reported a selection outside a ceiling the UPLOAD NODE
    /// ITSELF declares (Phase 1548) — a file larger than `maxBytes`, or more
    /// files than `maxFiles`. Carries the node id, which ceiling was missed, and
    /// the DECLARED bound; never the reported figure.
    ///
    /// **The declared bound is author vocabulary and the reported one is not.**
    /// `maxBytes` and `maxFiles` are written into the document by its author, so
    /// they are grade B in `docs/ACTION-LOG-PRIVACY.md`'s vocabulary and are
    /// what makes the line diagnosable. The size and count the client reported
    /// are facts about the READER'S OWN FILES, which is grade C — a log line
    /// carrying them would publish how large a document a named user tried to
    /// upload, to an always-on host log, from a rejection path.
    | UploadCeilingExceeded of nodeId: string * ceiling: string * declared: int

module RejectReason =
    /// A short, audit-log-shaped description (no payload values — those may be
    /// sensitive; the reason + node id + kind are the safe-to-log surface).
    ///
    /// **Phase 787 — that promise is now kept by CONSTRUCTION rather than by
    /// discipline.** It used to be false: `PayloadOutOfBounds` built its `detail`
    /// by interpolating the client's submitted value, and the SSE backend logs
    /// every rejection by default, so end-user form input reached an always-on
    /// host log through a function whose own doc comment said it could not. The
    /// three bounds checks below now name the bound that was missed and withhold
    /// the value that missed it, so there is no redaction step here to forget —
    /// the value never enters the reason.
    ///
    /// An author-declared NAME is deliberately still carried (a filter's name,
    /// a node id): that is grade B in `docs/ACTION-LOG-PRIVACY.md`'s vocabulary
    /// and is what makes the line diagnosable at all. What is withheld is grade
    /// C — anything the user typed or chose. A host that needs the offending
    /// value while developing logs the inbound event itself; that is a
    /// deliberate host opt-in at wiring time, which is the same party
    /// `ActionCaptureMode` puts the choice to.
    let describe (r: RejectReason) : string =
        match r with
        | RejectReason.UnknownNode id -> sprintf "unknown node '%s' (stale or forged id)" id
        | RejectReason.NodeUnavailable(id, detail) -> sprintf "node '%s' is unavailable: %s" id detail
        | RejectReason.IllegitimateEvent(id, ev, kind) ->
            sprintf "event '%s' illegitimate for node '%s' (%s)" ev id kind
        | RejectReason.PayloadOutOfBounds(id, detail) -> sprintf "payload out of bounds for node '%s': %s" id detail
        | RejectReason.DispatchDenied(id, act) -> sprintf "dispatch denied by policy for node '%s': %s" id act
        | RejectReason.BodyReadRefused(id, destination) ->
            sprintf
                "body read refused for node '%s': this upload streams to destination '%s', so its bytes may not enter the message loop"
                id
                destination
        | RejectReason.UploadCeilingExceeded(id, ceiling, declared) ->
            sprintf
                "upload ceiling exceeded for node '%s': the selection is outside the declared %s of %d"
                id
                ceiling
                declared

/// The successfully-validated, gated event — the boundary's output. `Action` is
/// `None` for a legitimate event with no server-resolvable action yet (the
/// driver no-ops). The driver interprets `Action`.
type ValidatedEvent<'Msg> =
    { Node: Node<'Msg>
      Action: Action<'Msg> option }

// ─── (b)/(c) shown and enabled checks (Phase 3354) ──────────────────────────

let private resolveBool (sources: Fuaran.UI.BindingSources) (binding: Binding<bool>) : bool option =
    match Fuaran.UI.Renderer.BindingResolver.resolveScalarBool sources binding with
    | Fuaran.UI.Renderer.BindingResolver.Resolved v -> Some v
    | _ -> None

let private isDisabledBinding (sources: Fuaran.UI.BindingSources) (disabled: Binding<bool> option) : bool =
    disabled |> Option.bind (resolveBool sources) |> Option.defaultValue false

let private isDisclosureOpen (sources: Fuaran.UI.BindingSources) (spec: DisclosureSpec<'Msg>) : bool =
    resolveBool sources spec.Open |> Option.defaultValue spec.DefaultOpen

let private isModalOpen (sources: Fuaran.UI.BindingSources) (spec: ModalSpec<'Msg>) : bool =
    resolveBool sources spec.Open |> Option.defaultValue false

let private activeTabIndex (sources: Fuaran.UI.BindingSources) (spec: TabsSpec<'Msg>) : int =
    let resolvedFromTag =
        match spec.TabTags, spec.ActiveTag with
        | Some tags, Some tagBinding ->
            Fuaran.UI.Renderer.BindingResolver.tryResolveScalarText sources tagBinding
            |> Option.bind (fun tag -> tags |> List.tryFindIndex ((=) tag))
        | _ -> None

    resolvedFromTag
    |> Option.orElseWith (fun () -> Fuaran.UI.Renderer.BindingResolver.tryResolve sources spec.ActiveIndex)
    |> Option.defaultValue 0
    |> max 0
    |> min (max 0 (spec.Children.Length - 1))

let private activeStepIndex (sources: Fuaran.UI.BindingSources) (spec: StepperSpec<'Msg>) : int =
    Fuaran.UI.Renderer.BindingResolver.tryResolve sources spec.ActiveStep
    |> Option.defaultValue 0

let private activeSwitchBranch (sources: Fuaran.UI.BindingSources) (spec: SwitchSpec<'Msg>) : Node<'Msg> =
    let selector: string option =
        match spec.On with
        | Binding.State(key, dv) ->
            match Map.tryFind key sources.State with
            | Some v -> Some(string v)
            | None -> dv
        | Binding.Selection(nodeId, _, dv, fld) ->
            let projector: obj -> obj =
                match fld with
                | Some f -> Binding.projectSelectionField<obj> f
                | None -> id

            Fuaran.UI.Renderer.BindingResolver.tryResolve
                sources
                (Binding.Selection(nodeId, projector, dv |> Option.map (fun s -> Unchecked.nonNull (box s)), fld))
            |> Option.map string
        | on -> Fuaran.UI.Renderer.BindingResolver.tryResolveScalarText sources on

    Fuaran.UI.Renderer.BindingResolver.selectSwitchCase sources selector spec.Cases
    |> Option.defaultValue spec.Default

let private envelopeAlternatives (node: Node<'Msg>) : Node<'Msg> list =
    [ match node.State with
      | Some s ->
          match s.OnLoading with
          | Some n -> yield n
          | None -> ()

          match s.OnEmpty with
          | Some n -> yield n
          | None -> ()
      | None -> ()
      match node.Fallback with
      | Some fb -> yield fb
      | None -> () ]

let private shownChildrenOf (sources: Fuaran.UI.BindingSources) (node: Node<'Msg>) : Node<'Msg> list =
    match node.Kind with
    | NodeKind.Disclosure spec ->
        (if isDisclosureOpen sources spec then spec.Children else [])
        @ envelopeAlternatives node
    | NodeKind.Modal spec ->
        (if isModalOpen sources spec then spec.Children else [])
        @ envelopeAlternatives node
    | NodeKind.Tabs spec ->
        let idx = activeTabIndex sources spec
        (spec.Children |> List.tryItem idx |> Option.toList) @ envelopeAlternatives node
    | NodeKind.Stepper spec ->
        let idx = activeStepIndex sources spec
        (spec.Children |> List.tryItem idx |> Option.toList) @ envelopeAlternatives node
    | NodeKind.Switch spec -> activeSwitchBranch sources spec :: envelopeAlternatives node
    | NodeKind.FragmentDecl _ -> envelopeAlternatives node
    | _ -> Fuaran.UI.NodeChildren.children Fuaran.UI.NodeChildren.Reach.keyed node

let rec private tryFindShown
    (sources: Fuaran.UI.BindingSources)
    (targetId: string)
    (node: Node<'Msg>)
    : Node<'Msg> option =
    if not (Fuaran.UI.Renderer.BindingResolver.isNodeVisible sources node) then
        None
    elif node.Id = targetId then
        Some node
    else
        shownChildrenOf sources node |> List.tryPick (tryFindShown sources targetId)

let rec private hiddenDetail (sources: Fuaran.UI.BindingSources) (targetId: string) (node: Node<'Msg>) : string option =
    let containsTarget (n: Node<'Msg>) =
        findNode (NodeId targetId) n |> Option.isSome

    if not (containsTarget node) then
        None
    elif not (Fuaran.UI.Renderer.BindingResolver.isNodeVisible sources node) then
        if node.Id = targetId then
            Some "node is hidden (visible is false)"
        else
            Some(sprintf "ancestor '%s' is hidden (visible is false)" node.Id)
    elif node.Id = targetId then
        None
    else
        match node.Kind with
        | NodeKind.Disclosure spec when not (isDisclosureOpen sources spec) && List.exists containsTarget spec.Children ->
            Some(sprintf "node is inside closed disclosure '%s'" node.Id)
        | NodeKind.Modal spec when not (isModalOpen sources spec) && List.exists containsTarget spec.Children ->
            Some(sprintf "node is inside closed modal '%s'" node.Id)
        | NodeKind.Tabs spec ->
            let idx = activeTabIndex sources spec
            let inActive = spec.Children |> List.tryItem idx |> Option.exists containsTarget

            if not inActive && List.exists containsTarget spec.Children then
                Some(sprintf "node is inside inactive tab of '%s'" node.Id)
            else
                shownChildrenOf sources node |> List.tryPick (hiddenDetail sources targetId)
        | NodeKind.Stepper spec ->
            let idx = activeStepIndex sources spec
            let inActive = spec.Children |> List.tryItem idx |> Option.exists containsTarget

            if not inActive && List.exists containsTarget spec.Children then
                Some(sprintf "node is inside inactive step of '%s'" node.Id)
            else
                shownChildrenOf sources node |> List.tryPick (hiddenDetail sources targetId)
        | NodeKind.Switch spec ->
            let active = activeSwitchBranch sources spec

            if containsTarget active then
                hiddenDetail sources targetId active
            elif
                List.exists (fun (c: SwitchCase<'Msg>) -> containsTarget c.Child) spec.Cases
                || containsTarget spec.Default
            then
                Some(sprintf "node is inside untaken switch branch of '%s'" node.Id)
            else
                envelopeAlternatives node |> List.tryPick (hiddenDetail sources targetId)
        | NodeKind.FragmentDecl spec when containsTarget spec.Body ->
            Some(sprintf "node is inside unexpanded fragment declaration '%s'" node.Id)
        | _ ->
            match shownChildrenOf sources node |> List.tryPick (hiddenDetail sources targetId) with
            | Some reason -> Some reason
            | None -> Some "node is not shown"

// ─── (d) event legitimacy ───────────────────────────────────────────────────

/// The DOM event names the shim may legitimately deliver for a node's kind.
/// Everything not interactive returns the empty set (default-deny: a `Heading`
/// or `Markdown` node accepts no events).
let legitimateEvents (node: Node<'Msg>) : Set<string> =
    match node.Kind with
    | NodeKind.Button _ -> set [ "click" ]
    | NodeKind.Select _ -> set [ "change" ]
    // A Form node receives its submit, plus field-level change/input that
    // bubble to the form (per-field addressing is the driver's form policy).
    //
    // Phase 1113 — a `Combobox` field needs no row of its own: it delivers
    // `input` as the reader types and `change` on commit, and BOTH already
    // bubble to the enclosing Form here (and to Filters below). The allow-list
    // is keyed by the node that RECEIVES the event, never by the control that
    // produced it, so a new field control widens no boundary — which is the
    // property worth stating rather than re-deriving at the next control.
    | NodeKind.Form _ -> set [ "submit"; "change"; "input" ]
    // Field-level change/input bubble to the Filters node; a segmented
    // filter's horizontal shape is per-option buttons, so its selection
    // arrives as a bubbled click (mirrors the tab-header path).
    | NodeKind.Filters _ -> set [ "change"; "input"; "click" ]
    // Phase 1115 — `dropTarget` / `acceptPaste` need no row of their own, and
    // the reason is stronger than the combobox's above: they are not new events
    // at all. A conformant client tier writes a dropped or pasted file into the
    // control's own `<input type="file">` and lets the input's ordinary `change`
    // fire, so an ingested file is INDISTINGUISHABLE here from a picked one —
    // same event name, same element, same `input.files` for `ReadFileBody` to
    // read. Widening this row would have implied a per-GESTURE keying the file
    // does not have, and admitting a `drop` or `paste` event name would have
    // opened a boundary nothing on the wire asks for.
    // Phase 1116 — `capture` needs no row either, and for a shorter reason than
    // the gestures above: it adds no listener anywhere. It is an attribute the
    // USER AGENT reads off the same `<input type="file">`, which then fires its
    // ordinary `change` with a file in `input.files` exactly as a picked one
    // would. A captured photo is indistinguishable here from a chosen one, on
    // purpose — that is what makes it reach `ReadFileBody` and this tier at all.
    | NodeKind.FileUpload _ -> set [ "change"; "file-read" ]
    // Tab headers + step headers + disclosure summaries arrive as
    // bubbled clicks.
    | NodeKind.Tabs _ -> set [ "click"; "change" ]
    | NodeKind.Stepper _ -> set [ "click"; "change" ]
    | NodeKind.Disclosure _ -> set [ "click"; "change"; "toggle" ]
    // Phase 3180 (D81) — a Box with bounded keyBindings is focusable (`tabindex="0"`)
    // and receives `keydown`; a Box without keyBindings remains inert (`Set.empty`).
    | NodeKind.Box spec when not (List.isEmpty spec.KeyBindings) -> set [ "keydown" ]
    // Phase 1473 — the print-break declarations on `Box` and `DataGrid` take no
    // row here, and the reason is the strongest of the three above: they admit
    // no event at all, in either direction. Nothing dispatches, nothing is
    // clicked, and the printing ACT is the reader's and their user agent's —
    // which is exactly the half of the ratified charter row that stayed out of
    // the language as host chrome. A `Box` therefore still falls to the
    // default-deny `Set.empty` below with the declarations present, as it does
    // without them, and this boundary is unmoved by the phase.
    //
    // Stated rather than left silent because the absence of a row is otherwise
    // indistinguishable from an oversight, and a later reader wondering whether
    // a paged surface needs an inbound event should find the answer here.
    //
    // Phase 1122 — `Switch` takes no row either, and this one is worth stating
    // most of all, because it LOOKS like it should. The phase gives a switch a
    // timed advance, arrow keys and a swipe, and every one of those is a
    // gesture the reader performs — so the obvious reading is that a new
    // inbound event has arrived at this boundary.
    //
    // It has not. All three write the switch's OWN state key, and a state
    // write is not an event: it reaches a server-driven session as whatever the
    // WRITING control already reports, exactly as an ordinary `Action.SetState`
    // does. The stage element itself dispatches nothing and is addressed by
    // nothing, so admitting an event name here would open a boundary no wire
    // member asks for — the `FileUpload` drop/paste ruling one kind over, and
    // for the same reason: the allow-list is keyed by the node that RECEIVES
    // an event, and this node receives none.
    //
    // A `Switch` therefore stays on the default-deny `Set.empty` below with an
    // interval declared, exactly as it does without one.
    //
    // Phase 1123 — a `DataGrid` declaring `transferOutKey` / `transferInKey`
    // takes no row either, on the `Switch` reasoning exactly and with one
    // addition specific to this phase. A transfer's whole effect is a record
    // written to a state key plus each end's own rows write, and every one of
    // those is a STATE WRITE reaching a server-driven session as an ordinary
    // `Action.SetState` — the sort header's and the pager's route, which needed
    // no row when they shipped and needs none now.
    //
    // The addition: this is the first affordance whose gesture SPANS TWO NODES,
    // and it is worth stating that the span changes nothing here. The allow-list
    // is keyed by the node that RECEIVES an event; a transfer has no receiving
    // node, because the two grids are the WRITERS of the gesture and never its
    // addressees. A row admitting `drop` on the target would have opened a
    // boundary that neither wire member asks for and that nothing on the
    // server-driven path could address.
    //
    // The SSR floor is the reason there is nothing to admit even in principle:
    // a static host emits neither the drag handle nor the place control (see
    // `docs/SSR.md`), so there is no element on that path for an event to
    // arrive at.
    | _ -> Set.empty

// ─── payload accessors ──────────────────────────────────────────────────────

let private tryStr key (p: Map<string, LiveValue>) =
    match Map.tryFind key p with
    | Some(LiveValue.Str s) -> Some s
    | _ -> None

let private tryBool key (p: Map<string, LiveValue>) =
    match Map.tryFind key p with
    | Some(LiveValue.Bool b) -> Some b
    | _ -> None

let private tryNum key (p: Map<string, LiveValue>) =
    match Map.tryFind key p with
    | Some(LiveValue.Num n) -> Some n
    | _ -> None

let private tryMenuIndex (p: Map<string, LiveValue>) : Result<int option, string> =
    match Map.tryFind "menuIndex" p with
    | None -> Ok None
    | Some(LiveValue.Num n) when
        not (System.Double.IsNaN n)
        && not (System.Double.IsInfinity n)
        && n = System.Math.Floor n
        ->
        Ok(Some(int n))
    | Some _ -> Error "menuIndex must be an integer"

/// The `string option` a Select / Choice change carries: `Str` → `Some`,
/// explicit `Null` (or absent) → `None`.
let private selectValue (p: Map<string, LiveValue>) : string option = tryStr "value" p

/// The target tab index carried by a Tabs event (`payload.index`, or
/// `payload.value` resolved through `spec.TabTags`).
let private tabTargetIndex (spec: TabsSpec<'Msg>) (ev: LiveEvent) : int option =
    match tryNum "index" ev.Payload with
    | Some i -> Some(int i)
    | None ->
        match tryStr "value" ev.Payload, spec.TabTags with
        | Some tag, Some tags -> List.tryFindIndex ((=) tag) tags
        | _ -> None

let private disabledDetail (sources: Fuaran.UI.BindingSources) (node: Node<'Msg>) (ev: LiveEvent) : string option =
    match node.Kind with
    | NodeKind.Button spec when isDisabledBinding sources spec.Disabled -> Some "control is disabled"
    | NodeKind.Button spec ->
        match tryMenuIndex ev.Payload with
        | Ok(Some idx) ->
            match List.tryItem idx spec.Menu with
            | Some item when item.Disabled -> Some "menu item is disabled"
            | _ -> None
        | _ -> None
    | NodeKind.Select spec when isDisabledBinding sources spec.Disabled -> Some "control is disabled"
    | NodeKind.Form spec when isDisabledBinding sources spec.Disabled -> Some "control is disabled"
    | NodeKind.FileUpload spec when isDisabledBinding sources spec.Disabled -> Some "control is disabled"
    | NodeKind.Toggle spec when isDisabledBinding sources spec.Disabled -> Some "control is disabled"
    | NodeKind.Tabs spec ->
        match spec.TabHeaders with
        | None -> None
        | Some headers ->
            match tabTargetIndex spec ev |> Option.bind (fun i -> List.tryItem i headers) with
            | Some header when isDisabledBinding sources header.Disabled -> Some "tab is disabled"
            | _ -> None
    | _ -> None

// ─── (e) payload bounds ─────────────────────────────────────────────────────

/// Check the payload is within the node's value space. Only the bounds we can
/// resolve *server-side without binding context* are enforced here (a Select
/// whose options are `Binding.Static`); dynamic bindings + per-field form bounds
/// are enforced downstream at interpret time. Returns `Ok ()` when in-bounds.
let private boundsCheck
    (sources: Fuaran.UI.BindingSources)
    (node: Node<'Msg>)
    (ev: LiveEvent)
    : Result<unit, RejectReason> =
    match node.Kind with
    | NodeKind.Button spec when ev.Event = "click" ->
        if Map.containsKey "open" ev.Payload then
            Ok()
        else
            match tryMenuIndex ev.Payload with
            | Error msg -> Error(RejectReason.PayloadOutOfBounds(ev.NodeId, msg))
            | Ok(Some idx) ->
                if idx >= 0 && idx < spec.Menu.Length then
                    Ok()
                else
                    Error(RejectReason.PayloadOutOfBounds(ev.NodeId, "menuIndex is out of bounds for Button.menu"))
            | Ok None ->
                if spec.OnClick.IsSome then
                    Ok()
                else
                    Error(RejectReason.PayloadOutOfBounds(ev.NodeId, "action-menu Button click requires menuIndex"))
    | NodeKind.Select(spec) when ev.Event = "change" ->
        match spec.Source, selectValue ev.Payload with
        | Binding.Static(Some options), Some chosen ->
            if options |> List.exists (fun o -> o.Value = chosen) then
                Ok()
            else
                // Phase 787 — the chosen value is the user's; name the bound, not it.
                Error(RejectReason.PayloadOutOfBounds(ev.NodeId, "submitted value is not among the select's options"))
        // Dynamic option source, or a clear-to-none change: accept (bounds
        // enforced at interpret time against live binding sources).
        | _ -> Ok()
    | NodeKind.Filters(spec) ->
        // A name-addressed filter event must name a filter the node declares
        // (a forged / stale name is attack surface, same as a forged nodeId),
        // and a choice-shaped filter with statically-resolved options must
        // receive one of them. Events without a `name` resolve to no action
        // downstream (the driver no-ops) — nothing to bound here.
        match tryStr "name" ev.Payload with
        | None -> Ok()
        | Some name ->
            match spec.Items |> List.tryFind (fun f -> f.Name = name) with
            | None ->
                // Phase 787 — an UNMATCHED name is client-supplied text, not an
                // author-declared one, so it is withheld like any other value.
                Error(RejectReason.PayloadOutOfBounds(ev.NodeId, "named filter is not declared on this node"))
            | Some f ->
                // Phase 3364 (D108) — refuse inbound mutations targeting a disabled filter chip.
                if isDisabledBinding sources f.Disabled then
                    Error(RejectReason.PayloadOutOfBounds(ev.NodeId, sprintf "filter '%s' is disabled" name))
                else
                    let checkOptions (options: Binding<SelectOption list>) =
                        match options, selectValue ev.Payload with
                        | Binding.Static(Some opts), Some chosen when chosen <> "" ->
                            if opts |> List.exists (fun o -> o.Value = chosen) then
                                Ok()
                            else
                                // Phase 787 — `name` matched a declared filter, so it is
                                // author-declared (grade B) and stays; `chosen` is the
                                // user's and goes.
                                Error(
                                    RejectReason.PayloadOutOfBounds(
                                        ev.NodeId,
                                        sprintf "submitted value is not among filter '%s' options" name
                                    )
                                )
                        // Dynamic option source, or a clear-to-none change: accept.
                        | _ -> Ok()

                    match f.Kind with
                    | FormFieldKind.Choice(options, _, _) -> checkOptions options
                    | FormFieldKind.SegmentedChoice(options, _, _, _) -> checkOptions options
                    // Phase 1113 — a combobox is bounds-checked exactly when it
                    // DECLARED itself bounded. `allowFreeText = true` is the author
                    // saying an off-list value is legitimate, so refusing one would
                    // refuse the shape the document asked for; `false` is the
                    // searchable select, and gets the select's check.
                    | FormFieldKind.Combobox(false, _, options, _) -> checkOptions options
                    | FormFieldKind.Combobox(true, _, _, _) -> Ok()
                    | _ -> Ok()
    // Phase 1117 — the op-stream discipline, held at the trust boundary rather
    // than left to convention.
    //
    // A `FileUpload` that declares a `destination` has said its bytes go to a
    // host-registered sink and that only a REFERENCE comes back. The
    // `file-read` event is the other route: it drives `Action.ReadFileBody`,
    // which reads the whole body into a string and hands it to the message loop
    // — where it is dispatched, recorded, and, in a host that persists its
    // authoring channel, hash-chained into a stream that replays forever. The
    // two routes are mutually exclusive by design, and this is where saying so
    // costs nothing and catches everything: a shim asking for the body of a
    // streaming upload is refused, whether it does so by an emitter's mistake
    // or by a forged event aimed squarely at the one path that puts a reader's
    // file into a durable record.
    //
    // The `change` event is UNTOUCHED. Selecting a file on a streaming upload
    // is ordinary and reports nothing about the file's contents; refusing it
    // would break the control rather than protect it.
    //
    // No new EVENT NAME is admitted here, on the standing ruling this file
    // applies to `dropTarget` / `acceptPaste` / `capture` / `Switch` /
    // `DataGrid` transfer: the allow-list is keyed by the node that RECEIVES an
    // event, and a streamed upload's result reaches a server-driven session as
    // a HOST WRITE to the control's reserved state slot — a state write is not
    // an event. What this member adds is a REFUSAL on an event already
    // admitted, not an admission.
    // Phase 1548 — the declared ceilings, checked at the same boundary and on
    // the same event, after the Phase 1117 refusal above (which is
    // unconditional for a streaming upload and so is the stronger statement
    // when both apply).
    //
    // What this refuses is the CONTINUATION: `Action.ReadFileBody`'s result
    // reaches the message loop through this event, so a refusal here is a body
    // that is dispatched nowhere, recorded nowhere, and hash-chained into no
    // durable stream. That is the language-level half of the ceiling. The
    // renderer floor refuses the read BEFORE it happens, and the transport
    // ceiling bounds what a connection may carry at all; the three are
    // complements, and none of them subsumes another.
    //
    // **What this check claims, stated exactly.** The shim reports the selected
    // file's `size` and the selection's `count`, and this gate measures those
    // REPORTED figures against the declared ceilings. It does not, and cannot,
    // verify the report: a forged event is free to understate a size. That is
    // not a gap this member can close — a byte count is a fact about a file the
    // server has not been given — and it is why the transport ceiling exists
    // beside it. What the check DOES buy is that a document's own declared
    // bound is enforced by the gate rather than left to the renderer's good
    // behaviour, so a client that reports honestly and reads anyway is refused,
    // and a client that does not report at all is treated as it always was.
    //
    // A MISSING figure is not a refusal, deliberately. A shim older than this
    // phase sends neither member, and refusing on absence would break every
    // deployed client the moment an author declared a ceiling — a
    // fail-closed-on-absence rule here would make the declaration a breaking
    // change rather than an additive one. Absence is the pre-1548 behaviour
    // exactly; a figure that IS reported is measured.
    | NodeKind.Box(spec) when ev.Event = "keydown" ->
        match tryStr "key" ev.Payload with
        | Some k when
            spec.KeyBindings
            |> List.exists (fun kb ->
                let tok =
                    match kb.Key with
                    | BoxKey.ArrowUp -> "ArrowUp"
                    | BoxKey.ArrowDown -> "ArrowDown"
                    | BoxKey.ArrowLeft -> "ArrowLeft"
                    | BoxKey.ArrowRight -> "ArrowRight"
                    | BoxKey.Enter -> "Enter"
                    | BoxKey.Escape -> "Escape"
                    | BoxKey.Home -> "Home"
                    | BoxKey.End -> "End"

                tok = k)
            ->
            Ok()
        | _ -> Error(RejectReason.PayloadOutOfBounds(ev.NodeId, "key is not among box keyBindings"))
    | NodeKind.FileUpload(spec) when ev.Event = "file-read" ->
        match spec.Destination with
        | Some destination -> Error(RejectReason.BodyReadRefused(ev.NodeId, destination))
        | None ->
            let over (name: string) (declared: int option) (reported: float option) =
                match declared, reported with
                | Some limit, Some n when n > float limit ->
                    Some(RejectReason.UploadCeilingExceeded(ev.NodeId, name, limit))
                | _ -> None

            match over "maxFiles" spec.MaxFiles (tryNum "count" ev.Payload) with
            | Some reason -> Error reason
            | None ->
                match over "maxBytes" spec.MaxBytes (tryNum "size" ev.Payload) with
                | Some reason -> Error reason
                | None -> Ok()
    | _ -> Ok()

// ─── action resolution ──────────────────────────────────────────────────────

/// The events on which a node's kind RESOLVES an action: the one event policy
/// `resolveAction` applies, to every kind, before it reads a payload (Phase
/// 2071). Always a subset of `legitimateEvents`, and equal to it for every kind
/// but one — a Form admits its fields' bubbled `change` / `input`, which are
/// the driver's form policy rather than the form's own action, so only
/// `submit` resolves `OnSubmit`.
///
/// Before 2071 the Button and Select arms each carried a guard of their own,
/// re-checking what `validate` had already enforced, while the Disclosure,
/// Tabs, Stepper and Filters arms carried none, so a direct caller resolved a
/// tab's action from any event name at all.
let private actionEvents (node: Node<'Msg>) : Set<string> =
    match node.Kind with
    | NodeKind.Form _ -> set [ "submit" ]
    | _ -> legitimateEvents node

let private resolveActionWith
    (sources: Fuaran.UI.BindingSources)
    (node: Node<'Msg>)
    (ev: LiveEvent)
    : Action<'Msg> option =
    match node.Kind with
    // The one event policy, ahead of every kind's arm; no arm guards its own.
    | _ when not ((actionEvents node).Contains ev.Event) -> None
    | NodeKind.Box(spec) ->
        match tryStr "key" ev.Payload with
        | Some k ->
            spec.KeyBindings
            |> List.tryFind (fun kb ->
                let tok =
                    match kb.Key with
                    | BoxKey.ArrowUp -> "ArrowUp"
                    | BoxKey.ArrowDown -> "ArrowDown"
                    | BoxKey.ArrowLeft -> "ArrowLeft"
                    | BoxKey.ArrowRight -> "ArrowRight"
                    | BoxKey.Enter -> "Enter"
                    | BoxKey.Escape -> "Escape"
                    | BoxKey.Home -> "Home"
                    | BoxKey.End -> "End"

                tok = k)
            |> Option.map _.Action
        | None -> None
    | NodeKind.Button(spec) ->
        if Map.containsKey "open" ev.Payload then
            None
        else
            match tryMenuIndex ev.Payload with
            | Ok(Some idx) ->
                spec.Menu
                |> List.tryItem idx
                |> Option.filter (fun item -> not item.Disabled)
                |> Option.map _.Action
            | Ok None -> spec.OnClick
            | Error _ -> None
    // `OnChange` is optional (Phase 426) — when absent, a single-select whose
    // `Value` binds `Binding.State` writes the chosen option back as a bounded
    // `Action.SetState`, mirroring the renderer's `writeBackTo` so bounded
    // loops and server-driven hosts update the store and re-resolve dependents.
    // An explicit `OnChange` closure still wins; other value shapes (absent,
    // `Filter`, `Static`, or multi-select) remain no-ops.
    | NodeKind.Select(spec) ->
        match spec.OnChange with
        | Some oc -> Some(oc (selectValue ev.Payload))
        | None when not spec.Multiple ->
            match spec.Value with
            | Some(Binding.State(key, _)) ->
                let value = selectValue ev.Payload |> Option.defaultValue ""
                Some(Action.SetState(key, Some(Fuaran.Core.JStr value), None))
            | _ -> None
        | None -> None
    | NodeKind.Form(spec) -> Some spec.OnSubmit
    | NodeKind.Filters(spec) ->
        // Name-addressed: the shim bridges the changed control's filter name
        // across as `payload.name` (`data-filter-name`); boundsCheck already
        // verified it names a declared filter and the value is in-bounds.
        // Choice-shaped filters mirror the renderer's clear-to-none contract:
        // the empty string (the placeholder option) resolves to `None`.
        match tryStr "name" ev.Payload with
        | None -> None
        | Some name ->
            spec.Items
            |> List.tryFind (fun f -> f.Name = name)
            |> Option.bind (fun f ->
                if isDisabledBinding sources f.Disabled then
                    None
                else
                    let chosen =
                        match selectValue ev.Payload with
                        | Some "" -> None
                        | v -> v

                    // `onChange` is optional (Phase 423) — a `None` (declarative) chip has no server-side
                    // action to dispatch (its write is the client-side FilterStore path), so the driver
                    // no-ops it just as it does the range filter.
                    match f.Kind with
                    | FormFieldKind.Text(_, FieldView.OnText onChange)
                    | FormFieldKind.TextArea(_, FieldView.OnText onChange, _) ->
                        onChange |> Option.map (fun oc -> oc (chosen |> Option.defaultValue ""))
                    | FormFieldKind.Choice(_, _, FieldView.OnChoice onChange) ->
                        onChange |> Option.map (fun oc -> oc chosen)
                    | FormFieldKind.SegmentedChoice(_, _, FieldView.OnChoice onChange, _) ->
                        onChange |> Option.map (fun oc -> oc chosen)
                    // Phase 1113 — the combobox's handler is the choice handler
                    // (`string option`), so the clear-to-none contract is the same.
                    | FormFieldKind.Combobox(_, FieldView.OnChoice onChange, _, _) ->
                        onChange |> Option.map (fun oc -> oc chosen)
                    // Numeric / bool / range / date chip payloads are not yet
                    // server-resolvable — the driver no-ops them (client store path).
                    | FormFieldKind.Number _
                    | FormFieldKind.RangedNumber _
                    | FormFieldKind.Range _
                    | FormFieldKind.Checkbox _
                    | FormFieldKind.Toggle _
                    | FormFieldKind.DateTime _
                    // Phase 725 — a DateTimeRange handler takes the (from, to) pair,
                    // not the single chosen string this resolution carries.
                    | FormFieldKind.DateTimeRange _
                    // Phase 1130 — a rating chip's handler takes a `float` and a
                    // colour chip's a `string`, neither of which is the `string
                    // option` this name-addressed resolution carries. The driver
                    // no-ops them, exactly as it does the numeric chips above: the
                    // declarative client-store path is what these chips use, and
                    // inventing a coercion here would resolve the WRONG action
                    // rather than none.
                    | FormFieldKind.Rating _
                    | FormFieldKind.Color _
                    // Phase 1121 — a token chip's handler takes a `string list`,
                    // which this name-addressed resolution cannot carry: it has one
                    // chosen string, and inventing a one-element list from it would
                    // resolve an action asserting the reader had removed every other
                    // token. The declarative client-store path is what these chips
                    // use, exactly as the numeric chips above.
                    | FormFieldKind.Tokens _
                    // Phase 2755 — a curve chip's handler takes a knot list, which
                    // one chosen string cannot carry, for the reason `Tokens` records.
                    | FormFieldKind.Curve _ -> None
                    | FormFieldKind.Slider _ -> None)
    | NodeKind.Disclosure(spec) ->
        // An explicit `open` (the shim sends the state the reader is switching
        // to) wins; with none, the event TOGGLES the tree's own open state
        // (Phase 2071). It used to default to `true`, so a payload-less click on
        // an open disclosure re-opened it and could never close it.
        // `OnToggle` is optional (Phase 426) — a `None` disclosure has no
        // server-side action; the driver no-ops it (the write-back default is
        // a client-side store path).
        let isOpen =
            tryBool "open" ev.Payload
            |> Option.defaultWith (fun () -> not (isDisclosureOpen sources spec))

        spec.OnToggle |> Option.map (fun ot -> ot isOpen)
    | NodeKind.Tabs(spec) ->
        // Dispatch what the client's composite tab handler dispatches (Phase
        // 2071): `OnSelect i`, then `OnSelectTag tags[i]` when the handler and
        // the tag overlay are both present — both, in that order, as one
        // `Chain`. The shim's click carries `index`; a tag-addressed `value`
        // resolves through `TabTags` to the same index, so a tag the overlay
        // does not declare dispatches nothing, exactly as no client click can
        // produce one. `OnSelect` / `OnSelectTag` are optional (Phase 426) —
        // an absent handler contributes nothing, and with neither the driver
        // no-ops.
        match tabTargetIndex spec ev with
        | None -> None
        | Some i ->
            let byIndex = spec.OnSelect |> Option.map (fun onSelect -> onSelect i)

            let byTag =
                match spec.OnSelectTag, spec.TabTags with
                | Some onTag, Some tags -> List.tryItem i tags |> Option.map onTag
                | _ -> None

            match byIndex, byTag with
            | Some a, Some b -> Some(Action.Chain [ a; b ])
            | Some a, None
            | None, Some a -> Some a
            | None, None -> None
    | NodeKind.Stepper(spec) ->
        // A step-header click: the shim bridges the clicked step's index
        // across as `payload.index` (`data-step-index`), mirroring tabs.
        // `OnSelect` is optional since the swap — same no-op posture as Tabs.
        match tryNum "index" ev.Payload, spec.OnSelect with
        | Some i, Some onSelect -> Some(onSelect (int i))
        | _ -> None
    | _ -> None

let resolveAction (node: Node<'Msg>) (ev: LiveEvent) : Action<'Msg> option =
    resolveActionWith Fuaran.UI.Renderer.BindingResolver.empty node ev

// ─── the gate ───────────────────────────────────────────────────────────────

/// A short, log-safe description of an `Action` for the dispatch-denied reason
/// (the action *constructor*, never payload values).
///
/// Phase 889 moved the implementation to `Fuaran.UI.Ops.ActionInvocation.describe`
/// and this delegates, so the reject sink and the user-action record cannot
/// drift into two different notions of "log-safe". The move carries ONE
/// behaviour change, deliberate: `Navigate` now prints its PATH, not the whole
/// route. A route's query string carries user data, and this text lands in a
/// host's logger through `RejectReason.describe` — so the pre-889 spelling was
/// leaking exactly what a log-safe describer exists to withhold.
let describeAction (a: Action<'Msg>) : string =
    Fuaran.UI.Ops.ActionInvocation.ActionInvocation.describe a

/// Validate one untrusted inbound event against the current tree + the host
/// dispatch policy. `canDispatch` is the injected gate — the host maps the
/// resolved `Action` to its renderer `ActionDescriptor` and consults
/// `IFuaranRuntime.CanDispatch` (so this core takes no renderer dependency).
/// Default-deny: the first failed check wins; success yields the resolved node
/// + gated action.
let validateWith
    (sources: Fuaran.UI.BindingSources)
    (canDispatch: Action<'Msg> -> bool)
    (tree: Node<'Msg>)
    (ev: LiveEvent)
    : Result<ValidatedEvent<'Msg>, RejectReason> =
    // (a) node exists.
    match findNode (NodeId ev.NodeId) tree with
    | None -> Error(RejectReason.UnknownNode ev.NodeId)
    | Some _ ->
        // (b) node is shown under the session's current state.
        match tryFindShown sources ev.NodeId tree with
        | None ->
            let detail =
                hiddenDetail sources ev.NodeId tree |> Option.defaultValue "node is not shown"

            Error(RejectReason.NodeUnavailable(ev.NodeId, detail))
        | Some node ->
            // (c) control is enabled under the session's current state.
            match disabledDetail sources node ev with
            | Some detail -> Error(RejectReason.NodeUnavailable(ev.NodeId, detail))
            | None ->
                // (d) event legitimate for the kind.
                if not ((legitimateEvents node).Contains ev.Event) then
                    Error(RejectReason.IllegitimateEvent(ev.NodeId, ev.Event, kindName node.Kind))
                else
                    // (e) payload in bounds.
                    match boundsCheck sources node ev with
                    | Error r -> Error r
                    | Ok() ->
                        // (f) resolved action passes the host policy gate.
                        match resolveActionWith sources node ev with
                        | None -> Ok { Node = node; Action = None }
                        | Some action ->
                            if canDispatch action then
                                Ok { Node = node; Action = Some action }
                            else
                                Error(RejectReason.DispatchDenied(ev.NodeId, describeAction action))

let validate
    (canDispatch: Action<'Msg> -> bool)
    (tree: Node<'Msg>)
    (ev: LiveEvent)
    : Result<ValidatedEvent<'Msg>, RejectReason> =
    validateWith Fuaran.UI.Renderer.BindingResolver.empty canDispatch tree ev
