module Fuaran.UI.ServerDriven.Tests.ValidationTests

// Phase 1152 — `Action.Dispatch` carries the IDL's `inProcessOnly` marking, which
// the generator renders as `[<Obsolete(…, false)>]`: FS0044 at every mention, and
// an error under this repo's `TreatWarningsAsErrors`. File-scoped rather than
// per-declaration because the mentions sit INSIDE `testList` expressions, where a
// lexical directive cannot be placed — this is the tightest form the file can
// express. A suite is not an authoring surface: these uses exist to PIN the marked
// case's behaviour, which is the one use the marking is not addressed to.
#nowarn "44"

// ─── Phase 152 Track C: the G1 inbound trust boundary ──────────────
//
// The trust boundary is the non-negotiable default-deny gate on the
// inbound (nodeId, event, payload) path. These assert each of the four
// checks (node-exists / event-legitimate / payload-in-bounds /
// dispatch-gated) rejects what it must, and that a clean event resolves
// the right typed Action. Pure + headless — no transport, no renderer.

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation

/// Distinguishable messages so we can assert the resolved Action.
type Msg =
    | Clicked
    | Picked of string option
    | Submitted
    | Toggled of bool
    | TabChosen of int
    | StepChosen of int
    | RegionFiltered of string option
    | NameFiltered of string

let private allow: Action<Msg> -> bool = fun _ -> true
let private deny: Action<Msg> -> bool = fun _ -> false

/// A tree: a dashboard holding a button, a static-option select, a form,
/// a disclosure and a tabs node — one of each interactive kind, plus a
/// non-interactive markdown leaf.
let private opt v : SelectOption =
    { Value = v
      Label = TextSource.Literal v }

let private tree: Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children =
                [ Fuaran.button
                      "btn"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Clicked) }
                  Fuaran.select
                      "sel"
                      { Defaults.select<Msg> with
                          Source = Binding.Static(Some [ opt "a"; opt "b" ])
                          OnChange = Some(fun v -> Action.Dispatch(Picked v)) }
                  Fuaran.form
                      "frm"
                      { Defaults.form<Msg> with
                          OnSubmit = Action.Dispatch Submitted }
                  Fuaran.disclosure
                      "disc"
                      { Defaults.disclosure<Msg> with
                          OnToggle = Some(fun b -> Action.Dispatch(Toggled b)) }
                  Fuaran.tabs
                      "tab"
                      { Defaults.tabs<Msg> with
                          OnSelect = Some(fun i -> Action.Dispatch(TabChosen i)) }
                  Fuaran.stepper
                      "stp"
                      { Defaults.stepper<Msg> with
                          OnSelect = Some(fun i -> Action.Dispatch(StepChosen i)) }
                  Fuaran.filters
                      "flt"
                      [ { Defaults.filter with
                            Name = "region"
                            Label = TextSource.Literal "Region"
                            Kind =
                                FormFieldKind.SegmentedChoice(
                                    Binding.Static(Some [ opt "north"; opt "south" ]),
                                    Some(FieldValue.ofText (Binding.Static None)),
                                    Some(FieldChange.ofChoice (fun v -> Action.Dispatch(RegionFiltered v))),
                                    Orientation.Horizontal
                                ) }
                        { Defaults.filter with
                            Name = "name"
                            Label = TextSource.Literal "Name"
                            Kind =
                                FormFieldKind.Text(
                                    Some(FieldValue.ofText (Binding.Static(Some ""))),
                                    Some(FieldChange.ofText (fun v -> Action.Dispatch(NameFiltered v)))
                                ) } ]
                  // Phase 1115 — an upload declaring BOTH ingress gestures. The
                  // fixture exists to verify (not to assert) that the two
                  // existing allow-list rows carry the new routes: a conformant
                  // client writes a dropped or pasted file into this control's
                  // own input, so what reaches this boundary is the ordinary
                  // `change` a pick produces.
                  Fuaran.fileUpload
                      "up"
                      { Defaults.fileUpload<Msg> with
                          Label = TextSource.Literal "Attach"
                          DropTarget = true
                          AcceptPaste = true }
                  // Phase 1117 — the STREAMING upload, beside the client-only
                  // one above. Two uploads rather than one flag on the existing
                  // one, deliberately: the refusal this phase adds is keyed on
                  // the declaration, so a single fixture could only ever prove
                  // one side of it, and the pair is what makes the assertion and
                  // its go-red twin the same event on two nodes that differ in
                  // exactly the member under test.
                  Fuaran.fileUpload
                      "up-stream"
                      { Defaults.fileUpload<Msg> with
                          Label = TextSource.Literal "Upload recordings"
                          Destination = Some "session-recordings" }
                  Fuaran.markdown "md" "just text" ] }

let private ev nodeId event payload =
    { ConnId = "c1"
      NodeId = nodeId
      Event = event
      Payload = Map.ofList payload
      LastSeq = 0 }

/// Assert the resolved action dispatches the expected Msg.
let private expectDispatch (r: Result<ValidatedEvent<Msg>, RejectReason>) (expected: Msg) (label: string) =
    match r with
    | Ok { Action = Some(Action.Dispatch m) } -> Expect.equal m expected label
    | other -> failtestf "%s — expected Ok(Dispatch %A), got %A" label expected other

[<Tests>]
let tests =
    testList
        "Validation (G1 trust boundary)"
        [ // ── (a) node existence ──
          test "unknown node id is rejected" {
              match validate allow tree (ev "ghost" "click" []) with
              | Error(RejectReason.UnknownNode "ghost") -> ()
              | other -> failtestf "expected UnknownNode, got %A" other
          }

          // ── (b) event legitimacy ──
          test "an illegitimate event for the kind is rejected" {
              // A markdown leaf accepts no events.
              match validate allow tree (ev "md" "click" []) with
              | Error(RejectReason.IllegitimateEvent("md", "click", _)) -> ()
              | other -> failtestf "expected IllegitimateEvent, got %A" other

              // A button accepts click, not change.
              match validate allow tree (ev "btn" "change" []) with
              | Error(RejectReason.IllegitimateEvent("btn", "change", _)) -> ()
              | other -> failtestf "expected IllegitimateEvent for btn change, got %A" other
          }

          // ── (c) payload bounds ──
          test "a select value outside its static options is rejected" {
              match validate allow tree (ev "sel" "change" [ "value", LiveValue.Str "zzz" ]) with
              | Error(RejectReason.PayloadOutOfBounds("sel", _)) -> ()
              | other -> failtestf "expected PayloadOutOfBounds, got %A" other
          }

          test "a select value within its static options is accepted" {
              expectDispatch
                  (validate allow tree (ev "sel" "change" [ "value", LiveValue.Str "a" ]))
                  (Picked(Some "a"))
                  "select 'a' resolves OnChange (Some a)"
          }

          test "a select cleared to none (null value) is accepted" {
              expectDispatch
                  (validate allow tree (ev "sel" "change" [ "value", LiveValue.Null ]))
                  (Picked None)
                  "null value resolves OnChange None"
          }

          // ── (d) dispatch policy gate ──
          test "a denied action is rejected even when structurally valid" {
              match validate deny tree (ev "btn" "click" []) with
              | Error(RejectReason.DispatchDenied("btn", _)) -> ()
              | other -> failtestf "expected DispatchDenied, got %A" other
          }

          // ── (c) Phase 1117 — the op-stream discipline at the boundary ──
          test "a body read on a STREAMING upload is refused" {
              // `file-read` drives `Action.ReadFileBody`, which puts the whole
              // body into the message loop and, on a host that persists its
              // authoring channel, into a hash-chained record that replays
              // forever. An upload that declares a destination has said its
              // bytes go to a sink and only a reference comes back, so the two
              // routes are mutually exclusive — and this is where saying so
              // catches a forged event aimed at exactly the path that puts a
              // reader's file into a durable record.
              match validate allow tree (ev "up-stream" "file-read" []) with
              | Error(RejectReason.BodyReadRefused("up-stream", "session-recordings")) -> ()
              | other -> failtestf "expected BodyReadRefused, got %A" other

              // The refusal is DENY-side of the gate too: it is a bounds check,
              // so it fires before the policy gate is consulted and a permissive
              // host is refused exactly as a denying one is. A rule that a
              // permissive host could opt out of would not be a discipline.
              match validate deny tree (ev "up-stream" "file-read" []) with
              | Error(RejectReason.BodyReadRefused("up-stream", _)) -> ()
              | other -> failtestf "expected BodyReadRefused under deny too, got %A" other
          }

          test "GO-RED TWIN: the same event on a CLIENT-ONLY upload is admitted" {
              // Without this the test above passes on a boundary that refuses
              // `file-read` outright, which would break every existing upload
              // rather than protect the streaming ones. The two nodes differ in
              // exactly one member.
              match validate allow tree (ev "up" "file-read" []) with
              | Ok { Action = None } -> ()
              | other -> failtestf "expected an admitted file-read on the client-only upload, got %A" other
          }

          test "a CHANGE on a streaming upload is untouched" {
              // Selecting a file on a streaming upload is ordinary and reports
              // nothing about the file's contents. Refusing it would break the
              // control rather than protect it — the refusal is scoped to the
              // route that carries a body, and this pins the scope.
              match validate allow tree (ev "up-stream" "change" []) with
              | Ok { Action = None } -> ()
              | other -> failtestf "expected an admitted change, got %A" other
          }

          test "no new EVENT NAME is admitted by the destination declaration" {
              // The standing ruling this file applies to `dropTarget` /
              // `acceptPaste` / `capture` / `Switch` / grid transfer: the
              // allow-list is keyed by the node that RECEIVES an event, and a
              // streamed upload's result reaches a session as a HOST WRITE to
              // the control's reserved state slot. A state write is not an
              // event, so there is nothing here to admit.
              for attempted in [ "upload"; "progress"; "uploaded" ] do
                  match validate allow tree (ev "up-stream" attempted []) with
                  | Error(RejectReason.IllegitimateEvent("up-stream", e, _)) ->
                      Expect.equal e attempted "the refusal names the event attempted"
                  | other -> failtestf "expected IllegitimateEvent for '%s', got %A" attempted other
          }

          test "the refusal's log line names the destination and withholds everything else" {
              let line =
                  RejectReason.describe (RejectReason.BodyReadRefused("up-stream", "session-recordings"))

              Expect.stringContains line "session-recordings" "the author-declared destination is named"
              Expect.stringContains line "up-stream" "and the node"
              // The Phase 787 rule: an author-declared name is grade B and stays;
              // anything the reader supplied is grade C and never enters. There
              // is nothing of the reader's in this reason by construction — the
              // payload is not read at all on this path.
              Expect.isFalse (line.Contains "\"") "no quoted client payload in the reason"
          }

          // ── happy paths per interactive kind ──
          test "button click resolves OnClick" {
              expectDispatch (validate allow tree (ev "btn" "click" [])) Clicked "button click"
          }

          test "form submit resolves OnSubmit" {
              expectDispatch (validate allow tree (ev "frm" "submit" [])) Submitted "form submit"
          }

          test "a payload-less disclosure click toggles a closed disclosure open" {
              expectDispatch
                  (validate allow tree (ev "disc" "click" []))
                  (Toggled true)
                  "closed disclosure toggles open"

              expectDispatch
                  (validate allow tree (ev "disc" "change" [ "open", LiveValue.Bool false ]))
                  (Toggled false)
                  "disclosure explicit open=false"
          }

          test "tabs click with an index resolves OnSelect" {
              expectDispatch
                  (validate allow tree (ev "tab" "click" [ "index", LiveValue.Num 2.0 ]))
                  (TabChosen 2)
                  "tabs index 2"
          }

          test "stepper click with an index resolves OnSelect" {
              expectDispatch
                  (validate allow tree (ev "stp" "click" [ "index", LiveValue.Num 1.0 ]))
                  (StepChosen 1)
                  "stepper index 1"
          }

          test "stepper click without an index no-ops (Action = None)" {
              match validate allow tree (ev "stp" "click" []) with
              | Ok { Action = None } -> ()
              | other -> failtestf "expected Ok(Action = None), got %A" other
          }

          // ── Filters: name-addressed resolution ──
          test "a segmented filter click resolves the named filter's OnChange" {
              expectDispatch
                  (validate
                      allow
                      tree
                      (ev "flt" "click" [ "name", LiveValue.Str "region"; "value", LiveValue.Str "north" ]))
                  (RegionFiltered(Some "north"))
                  "segmented filter pick"
          }

          test "a segmented filter change cleared to empty resolves None" {
              expectDispatch
                  (validate allow tree (ev "flt" "change" [ "name", LiveValue.Str "region"; "value", LiveValue.Str "" ]))
                  (RegionFiltered None)
                  "segmented filter clear"
          }

          test "a text filter input resolves the named filter's OnChange" {
              expectDispatch
                  (validate allow tree (ev "flt" "input" [ "name", LiveValue.Str "name"; "value", LiveValue.Str "ada" ]))
                  (NameFiltered "ada")
                  "text filter input"
          }

          test "a segmented filter value outside its static options is rejected" {
              match
                  validate allow tree (ev "flt" "change" [ "name", LiveValue.Str "region"; "value", LiveValue.Str "x" ])
              with
              | Error(RejectReason.PayloadOutOfBounds("flt", _)) -> ()
              | other -> failtestf "expected PayloadOutOfBounds, got %A" other
          }

          test "a filter name the node does not declare is rejected" {
              match
                  validate allow tree (ev "flt" "change" [ "name", LiveValue.Str "ghost"; "value", LiveValue.Str "a" ])
              with
              | Error(RejectReason.PayloadOutOfBounds("flt", _)) -> ()
              | other -> failtestf "expected PayloadOutOfBounds for forged filter name, got %A" other
          }

          test "a filters event without a name no-ops (Action = None)" {
              match validate allow tree (ev "flt" "change" [ "value", LiveValue.Str "north" ]) with
              | Ok { Action = None } -> ()
              | other -> failtestf "expected Ok(Action = None), got %A" other
          }

          // ── reject-reason descriptions are log-safe (no payload values) ──
          //
          // Phase 787. The previous test here HAND-CONSTRUCTED a reason carrying
          // `'zzz' not among the select's options` and asserted only that the
          // node id survived — so it passed while `describe` was echoing the very
          // value its doc comment promised to withhold. The poison now goes in
          // through `validate`, the way a user's input actually arrives, and the
          // assertion is about what comes OUT.
          //
          // The idiom is `docs/ACTION-LOG-PRIVACY.md`'s poison scan: a
          // distinctive string in every value position, asserted absent from the
          // describer — and the fixture proved non-vacuous, so a scan that
          // stopped feeding poison (or a describer that returned nothing) cannot
          // pass by saying nothing at all.
          test "PayloadOutOfBounds describes without leaking the submitted value" {
              let poison = "PZN-4f1c-payload-poison"

              let describeReject label r =
                  match r with
                  | Error(reason: RejectReason) -> RejectReason.describe reason
                  | other -> failtestf "%s — expected a reject, got %A" label other

              // (1) a select value outside its static options.
              let selDetail =
                  validate allow tree (ev "sel" "change" [ "value", LiveValue.Str poison ])
                  |> describeReject "select bounds"

              // (2) a filter NAME the node does not declare — client-supplied text,
              //     not an author-declared name, so it is withheld too.
              let ghostDetail =
                  validate allow tree (ev "flt" "change" [ "name", LiveValue.Str poison; "value", LiveValue.Str "a" ])
                  |> describeReject "forged filter name"

              // (3) a segmented filter value outside its declared options.
              let fltDetail =
                  validate
                      allow
                      tree
                      (ev "flt" "change" [ "name", LiveValue.Str "region"; "value", LiveValue.Str poison ])
                  |> describeReject "filter option bounds"

              for label, d in
                  [ "select bounds", selDetail
                    "forged filter name", ghostDetail
                    "filter option bounds", fltDetail ] do
                  Expect.isFalse (d.Contains poison) (label + " — the submitted value must not reach the log line")

              // Non-vacuity, both halves. The describers still SAY something
              // diagnosable — the node id on all three, and the author-declared
              // filter name on the one where it is grade B — so a describer that
              // returned "" would fail here rather than pass the poison check by
              // emitting nothing.
              for label, d in
                  [ "select bounds", selDetail
                    "forged filter name", ghostDetail
                    "filter option bounds", fltDetail ] do
                  Expect.isTrue (d.Length > 0) (label + " — describe must not be empty")

              Expect.stringContains selDetail "sel" "select reject names the node"
              Expect.stringContains ghostDetail "flt" "forged-name reject names the node"
              Expect.stringContains fltDetail "region" "the author-declared filter name is grade B and stays"

              // And the poison really was in the input — so this test cannot pass
              // by feeding an event that never carried it.
              let fed = ev "sel" "change" [ "value", LiveValue.Str poison ]

              Expect.equal
                  (Map.tryFind "value" fed.Payload)
                  (Some(LiveValue.Str poison))
                  "the fixture carries the poison"
          }

          // ── Phase 1115: the ingress gestures widen no boundary ──
          //
          // The phase's task was to CONFIRM the existing rows cover the drop and
          // paste routes rather than to assert it, and this is the confirmation.
          // It is a driver fixture and not a comment because the claim is about
          // what THIS function admits, and a comment claiming coverage is
          // exactly the shape that goes quietly wrong at the next control.
          test "an upload declaring dropTarget / acceptPaste admits the SAME two events and no more" {
              // The routes a conformant client actually delivers. A dropped file
              // is written into the control's own input, so the boundary sees
              // `change`; `ReadFileBody`'s body comes back as `file-read`.
              // Neither resolves a server-side action — the file is browser-held
              // — so `Action = None` is the pass, not a miss.
              for event in [ "change"; "file-read" ] do
                  match validate allow tree (ev "up" event []) with
                  | Ok { Action = None } -> ()
                  | other -> failtestf "expected the upload's '%s' to be admitted with no action, got %A" event other

              // And the gestures themselves are NOT event names. A host that
              // invented `drop` or `paste` on the wire would be refused here,
              // which is what makes "no new event vocabulary" checkable rather
              // than merely stated.
              for event in [ "drop"; "paste"; "dragover" ] do
                  match validate allow tree (ev "up" event []) with
                  | Error(RejectReason.IllegitimateEvent("up", e, _)) ->
                      Expect.equal e event "the refused event is named"
                  | other -> failtestf "expected '%s' to be illegitimate on an upload, got %A" event other
          }

          test "the upload's admitted events do not depend on the gesture declarations" {
              // The row is keyed by the node's KIND, so a plain upload and a
              // drop-accepting one admit the same set. Asserting it here is what
              // stops a later phase quietly making the allow-list gesture-aware.
              let plain: Node<Msg> =
                  Fuaran.fileUpload
                      "plain"
                      { Defaults.fileUpload<Msg> with
                          Label = TextSource.Literal "Attach" }

              let declared: Node<Msg> =
                  Fuaran.fileUpload
                      "declared"
                      { Defaults.fileUpload<Msg> with
                          Label = TextSource.Literal "Attach"
                          DropTarget = true
                          AcceptPaste = true }

              Expect.equal
                  (legitimateEvents declared)
                  (legitimateEvents plain)
                  "declaring an ingress gesture changes nothing about which events the boundary admits"
          }

          test
              "Box with KeyBindings admits keydown, enforces declared keys, and resolves actions through CanDispatch; empty Box stays inert" {
              let inertBox = Fuaran.section "bx-inert" [ Fuaran.markdown "bxm" "hi" ]

              let boundBox =
                  Fuaran.section "bx-keys" [ Fuaran.markdown "bxm2" "hi" ]
                  |> Fuaran.withKeyBindings
                      [ { Key = BoxKey.Enter
                          Action = Action.Dispatch Submitted } ]

              Expect.isEmpty (legitimateEvents inertBox) "Box without keyBindings rejects all events"

              match validate allow boundBox (ev "bx-keys" "keydown" [ "key", LiveValue.Str "Enter" ]) with
              | Ok { Action = Some(Action.Dispatch Submitted) } -> ()
              | other -> failtestf "expected Enter keydown to resolve Submitted, got %A" other

              match validate deny boundBox (ev "bx-keys" "keydown" [ "key", LiveValue.Str "Enter" ]) with
              | Error(RejectReason.DispatchDenied("bx-keys", _)) -> ()
              | other -> failtestf "expected DispatchDenied when policy rejects, got %A" other

              match validate allow boundBox (ev "bx-keys" "keydown" [ "key", LiveValue.Str "ArrowUp" ]) with
              | Error(RejectReason.PayloadOutOfBounds("bx-keys", _)) -> ()
              | other -> failtestf "expected unbound key to fail boundsCheck, got %A" other
          }

          test
              "declarative State-bound Select resolves change to SetState, respects OnChange precedence and CanDispatch, and leaves other shapes inert" {
              let stateSelect =
                  Fuaran.select
                      "region"
                      { Defaults.select<Msg> with
                          Source = Binding.Static(Some [ opt "All"; opt "North"; opt "South" ])
                          Value = Some(Binding.State("explorer.region", Some "All")) }

              match validate allow stateSelect (ev "region" "change" [ "value", LiveValue.Str "North" ]) with
              | Ok { Action = Some(Action.SetState("explorer.region", Some(Fuaran.Core.JStr "North"), None)) } -> ()
              | other -> failtestf "expected SetState(explorer.region, North), got %A" other

              match validate allow stateSelect (ev "region" "change" [ "value", LiveValue.Null ]) with
              | Ok { Action = Some(Action.SetState("explorer.region", Some(Fuaran.Core.JStr ""), None)) } -> ()
              | other -> failtestf "expected SetState(explorer.region, empty) on clear, got %A" other

              match validate deny stateSelect (ev "region" "change" [ "value", LiveValue.Str "North" ]) with
              | Error(RejectReason.DispatchDenied("region", _)) -> ()
              | other -> failtestf "expected DispatchDenied when host policy refuses SetState, got %A" other

              match validate allow stateSelect (ev "region" "change" [ "value", LiveValue.Str "East" ]) with
              | Error(RejectReason.PayloadOutOfBounds("region", _)) -> ()
              | other -> failtestf "expected PayloadOutOfBounds for off-list value, got %A" other

              let explicitHandlerWins =
                  Fuaran.select
                      "region-handler"
                      { Defaults.select<Msg> with
                          Source = Binding.Static(Some [ opt "All"; opt "North" ])
                          Value = Some(Binding.State("explorer.region", Some "All"))
                          OnChange = Some(fun v -> Action.Dispatch(Picked v)) }

              expectDispatch
                  (validate allow explicitHandlerWins (ev "region-handler" "change" [ "value", LiveValue.Str "North" ]))
                  (Picked(Some "North"))
                  "explicit OnChange wins over State write-back"

              let filterSelect =
                  Fuaran.select
                      "region-filter"
                      { Defaults.select<Msg> with
                          Source = Binding.Static(Some [ opt "All"; opt "North" ])
                          Value = Some(Binding.Filter("explorer.region", Some "All")) }

              match validate allow filterSelect (ev "region-filter" "change" [ "value", LiveValue.Str "North" ]) with
              | Ok { Action = None } -> ()
              | other -> failtestf "expected Filter-bound Select to resolve no action, got %A" other

              let unboundSelect =
                  Fuaran.select
                      "region-none"
                      { Defaults.select<Msg> with
                          Source = Binding.Static(Some [ opt "All"; opt "North" ]) }

              match validate allow unboundSelect (ev "region-none" "change" [ "value", LiveValue.Str "North" ]) with
              | Ok { Action = None } -> ()
              | other -> failtestf "expected unbound Select to resolve no action, got %A" other
          }

          test "Phase 3364 (D108): disabled FilterSpec chip refuses inbound change with PayloadOutOfBounds" {
              let lockedChip =
                  { Defaults.filter<Msg> with
                      Name = "locked"
                      Label = TextSource.Literal "Locked"
                      Kind =
                          FormFieldKind.Text(
                              Some(FieldValue.ofText (Binding.Static(Some ""))),
                              Some(FieldChange.ofText (fun _ -> Action.Dispatch Clicked))
                          ) }
                  |> Filter.withDisabled (Binding.Static(Some true))

              let activeChip =
                  { Defaults.filter<Msg> with
                      Name = "active"
                      Label = TextSource.Literal "Active"
                      Kind =
                          FormFieldKind.Text(
                              Some(FieldValue.ofText (Binding.Static(Some ""))),
                              Some(FieldChange.ofText (fun _ -> Action.Dispatch Clicked))
                          ) }

              let flNode = Fuaran.filters "fl-gate" [ lockedChip; activeChip ]

              match
                  validate
                      allow
                      flNode
                      (ev "fl-gate" "change" [ "name", LiveValue.Str "locked"; "value", LiveValue.Str "x" ])
              with
              | Error(RejectReason.PayloadOutOfBounds("fl-gate", _)) -> ()
              | other -> failtestf "expected PayloadOutOfBounds for disabled filter chip, got %A" other

              expectDispatch
                  (validate
                      allow
                      flNode
                      (ev "fl-gate" "change" [ "name", LiveValue.Str "active"; "value", LiveValue.Str "x" ]))
                  Clicked
                  "enabled sibling chip still dispatches"
          }

          // ── Phase 3354: disabled controls and unshown/hidden subtrees ──────

          test "Phase 3354: disabled Button click is refused with NodeUnavailable and accepted once enabled" {
              let mkBtn disabledBinding =
                  Fuaran.button
                      "btn-d"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Clicked)
                          Disabled = Some disabledBinding }

              match validate allow (mkBtn (Binding.Static(Some true))) (ev "btn-d" "click" []) with
              | Error(RejectReason.NodeUnavailable("btn-d", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for static disabled button, got %A" other

              expectDispatch
                  (validate allow (mkBtn (Binding.Static(Some false))) (ev "btn-d" "click" []))
                  Clicked
                  "static enabled button dispatches"

              // State-bound disabled resolved via validateWith.
              let stateBtn = mkBtn (Binding.State("btn.locked", Some false))

              let nn (x: 'a) : obj = Unchecked.nonNull (box x)

              let lockedSources =
                  { BindingSources.empty with
                      State = Map.ofList [ "btn.locked", nn true ] }

              let unlockedSources =
                  { BindingSources.empty with
                      State = Map.ofList [ "btn.locked", nn false ] }

              match validateWith lockedSources allow stateBtn (ev "btn-d" "click" []) with
              | Error(RejectReason.NodeUnavailable("btn-d", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for state-disabled button, got %A" other

              expectDispatch
                  (validateWith unlockedSources allow stateBtn (ev "btn-d" "click" []))
                  Clicked
                  "state-enabled button dispatches"
          }

          test "Phase 3354: disabled Select change is refused with NodeUnavailable and accepted once enabled" {
              let mkSel disabledBinding =
                  Fuaran.select
                      "sel-d"
                      { Defaults.select<Msg> with
                          Source = Binding.Static(Some [ opt "a"; opt "b" ])
                          OnChange = Some(fun v -> Action.Dispatch(Picked v))
                          Disabled = Some disabledBinding }

              match
                  validate
                      allow
                      (mkSel (Binding.Static(Some true)))
                      (ev "sel-d" "change" [ "value", LiveValue.Str "a" ])
              with
              | Error(RejectReason.NodeUnavailable("sel-d", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for disabled select, got %A" other

              expectDispatch
                  (validate
                      allow
                      (mkSel (Binding.Static(Some false)))
                      (ev "sel-d" "change" [ "value", LiveValue.Str "a" ]))
                  (Picked(Some "a"))
                  "enabled select dispatches"
          }

          test "Phase 3354: disabled Form submit is refused with NodeUnavailable and accepted once enabled" {
              let mkForm disabledBinding =
                  Fuaran.form
                      "frm-d"
                      { Defaults.form<Msg> with
                          OnSubmit = Action.Dispatch Submitted
                          Disabled = Some disabledBinding }

              match validate allow (mkForm (Binding.Static(Some true))) (ev "frm-d" "submit" []) with
              | Error(RejectReason.NodeUnavailable("frm-d", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for disabled form submit, got %A" other

              expectDispatch
                  (validate allow (mkForm (Binding.Static(Some false))) (ev "frm-d" "submit" []))
                  Submitted
                  "enabled form submit dispatches"
          }

          test "Phase 3354: disabled FileUpload and Toggle are refused with NodeUnavailable" {
              let disabledUpload =
                  Fuaran.fileUpload
                      "up-d"
                      { Defaults.fileUpload<Msg> with
                          Disabled = Some(Binding.Static(Some true)) }

              match validate allow disabledUpload (ev "up-d" "change" []) with
              | Error(RejectReason.NodeUnavailable("up-d", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for disabled FileUpload, got %A" other

              let enabledUpload =
                  Fuaran.fileUpload
                      "up-d"
                      { Defaults.fileUpload<Msg> with
                          Disabled = Some(Binding.Static(Some false)) }

              match validate allow enabledUpload (ev "up-d" "change" []) with
              | Ok { Action = None } -> ()
              | other -> failtestf "expected Ok for enabled FileUpload, got %A" other

              let disabledToggle =
                  Fuaran.toggle
                      "tog-d"
                      { Defaults.toggle<Msg> with
                          Disabled = Some(Binding.Static(Some true)) }

              match validate allow disabledToggle (ev "tog-d" "click" []) with
              | Error(RejectReason.NodeUnavailable("tog-d", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for disabled Toggle, got %A" other
          }

          test "Phase 3354: node inside closed Disclosure is refused; Disclosure itself and open Disclosure accept" {
              let innerBtn =
                  Fuaran.button
                      "inner-disc"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Clicked) }

              let closedDisc =
                  Fuaran.disclosure
                      "disc-gate"
                      { Defaults.disclosure<Msg> with
                          Open = Binding.Static(Some false)
                          DefaultOpen = false
                          OnToggle = Some(fun b -> Action.Dispatch(Toggled b))
                          Children = [ innerBtn ] }

              match validate allow closedDisc (ev "inner-disc" "click" []) with
              | Error(RejectReason.NodeUnavailable("inner-disc", _)) -> ()
              | other -> failtestf "expected NodeUnavailable inside closed disclosure, got %A" other

              // The closed Disclosure node itself must remain toggleable so a user can open it.
              expectDispatch
                  (validate allow closedDisc (ev "disc-gate" "toggle" [ "open", LiveValue.Bool true ]))
                  (Toggled true)
                  "closed disclosure summary itself still accepts toggle"

              let openDisc =
                  Fuaran.disclosure
                      "disc-gate"
                      { Defaults.disclosure<Msg> with
                          Open = Binding.Static(Some true)
                          DefaultOpen = false
                          Children = [ innerBtn ] }

              expectDispatch
                  (validate allow openDisc (ev "inner-disc" "click" []))
                  Clicked
                  "button inside open disclosure dispatches"

              // State-bound disclosure open resolved via validateWith.
              let stateDisc =
                  Fuaran.disclosure
                      "disc-state"
                      { Defaults.disclosure<Msg> with
                          Open = Binding.State("disc.open", None)
                          DefaultOpen = false
                          Children = [ innerBtn ] }

              match validateWith BindingSources.empty allow stateDisc (ev "inner-disc" "click" []) with
              | Error(RejectReason.NodeUnavailable("inner-disc", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for unresolved-closed disclosure, got %A" other

              let openSources =
                  { BindingSources.empty with
                      State = Map.ofList [ "disc.open", Unchecked.nonNull (box true) ] }

              expectDispatch
                  (validateWith openSources allow stateDisc (ev "inner-disc" "click" []))
                  Clicked
                  "button inside state-opened disclosure dispatches"
          }

          test "Phase 3354: node inside untaken Switch branch is refused and accepted when branch is active" {
              let btnA =
                  Fuaran.button
                      "sw-a"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Clicked) }

              let btnB =
                  Fuaran.button
                      "sw-b"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Submitted) }

              let btnDef =
                  Fuaran.button
                      "sw-def"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch(TabChosen 0)) }

              let swNode =
                  Fuaran.``switch``
                      "sw-gate"
                      { Defaults.``switch``<Msg> with
                          On = Binding.State("sw.mode", Some "a")
                          Cases =
                              [ { Match = Some "a"
                                  When = None
                                  Child = btnA }
                                { Match = Some "b"
                                  When = None
                                  Child = btnB } ]
                          Default = btnDef }

              // Default selector is "a": sw-a is shown; sw-b and sw-def are untaken.
              expectDispatch (validate allow swNode (ev "sw-a" "click" [])) Clicked "taken branch 'a' dispatches"

              match validate allow swNode (ev "sw-b" "click" []) with
              | Error(RejectReason.NodeUnavailable("sw-b", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for untaken branch 'b', got %A" other

              match validate allow swNode (ev "sw-def" "click" []) with
              | Error(RejectReason.NodeUnavailable("sw-def", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for untaken default branch, got %A" other

              // Switching state to "b" admits sw-b and refuses sw-a.
              let modeB =
                  { BindingSources.empty with
                      State = Map.ofList [ "sw.mode", Unchecked.nonNull (box "b") ] }

              expectDispatch
                  (validateWith modeB allow swNode (ev "sw-b" "click" []))
                  Submitted
                  "newly taken branch 'b' dispatches"

              match validateWith modeB allow swNode (ev "sw-a" "click" []) with
              | Error(RejectReason.NodeUnavailable("sw-a", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for now-untaken branch 'a', got %A" other

              // Switching state to unmatched value activates default.
              let modeOther =
                  { BindingSources.empty with
                      State = Map.ofList [ "sw.mode", Unchecked.nonNull (box "other") ] }

              expectDispatch
                  (validateWith modeOther allow swNode (ev "sw-def" "click" []))
                  (TabChosen 0)
                  "default branch dispatches when no case matches"

              // Predicate `when` branch.
              let predSwitch =
                  Fuaran.``switch``
                      "sw-pred"
                      { Defaults.``switch``<Msg> with
                          On = Binding.Static None
                          Cases =
                              [ { Match = None
                                  When = Some(Binding.State("sw.flag", Some false))
                                  Child = btnA } ]
                          Default = btnDef }

              match validate allow predSwitch (ev "sw-a" "click" []) with
              | Error(RejectReason.NodeUnavailable("sw-a", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for false predicate branch, got %A" other

              let flagTrue =
                  { BindingSources.empty with
                      State = Map.ofList [ "sw.flag", Unchecked.nonNull (box true) ] }

              expectDispatch
                  (validateWith flagTrue allow predSwitch (ev "sw-a" "click" []))
                  Clicked
                  "true predicate branch dispatches"
          }

          test "Phase 3354: inactive Tabs panel, disabled TabHeader, inactive Stepper, closed Modal, visible=false" {
              let btn0 =
                  Fuaran.button
                      "tab-btn-0"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Clicked) }

              let btn1 =
                  Fuaran.button
                      "tab-btn-1"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Submitted) }

              let tabsNode =
                  Fuaran.tabs
                      "tabs-gate"
                      { Defaults.tabs<Msg> with
                          ActiveIndex = Binding.State("tab.idx", Some 0)
                          OnSelect = Some(fun i -> Action.Dispatch(TabChosen i))
                          TabHeaders =
                              Some
                                  [ { Label = TextSource.Literal "First"
                                      Icon = None
                                      Disabled = None }
                                    { Label = TextSource.Literal "Second"
                                      Icon = None
                                      Disabled = Some(Binding.Static(Some true)) } ]
                          Children = [ btn0; btn1 ] }

              expectDispatch
                  (validate allow tabsNode (ev "tab-btn-0" "click" []))
                  Clicked
                  "active tab 0 child dispatches"

              match validate allow tabsNode (ev "tab-btn-1" "click" []) with
              | Error(RejectReason.NodeUnavailable("tab-btn-1", _)) -> ()
              | other -> failtestf "expected NodeUnavailable inside inactive tab 1, got %A" other

              // Clicking disabled tab header 1 is refused; enabled tab header 0 is accepted.
              match validate allow tabsNode (ev "tabs-gate" "click" [ "index", LiveValue.Num 1.0 ]) with
              | Error(RejectReason.NodeUnavailable("tabs-gate", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for disabled tab header, got %A" other

              expectDispatch
                  (validate allow tabsNode (ev "tabs-gate" "click" [ "index", LiveValue.Num 0.0 ]))
                  (TabChosen 0)
                  "enabled tab header 0 dispatches"

              // Moving active tab to 1 shows tab-btn-1 and hides tab-btn-0.
              let tab1Sources =
                  { BindingSources.empty with
                      State = Map.ofList [ "tab.idx", Unchecked.nonNull (box 1) ] }

              expectDispatch
                  (validateWith tab1Sources allow tabsNode (ev "tab-btn-1" "click" []))
                  Submitted
                  "newly active tab 1 child dispatches"

              // Inactive Stepper step.
              let stpNode =
                  Fuaran.stepper
                      "stp-gate"
                      { Defaults.stepper<Msg> with
                          ActiveStep = Binding.Static(Some 0)
                          Children = [ btn0; btn1 ] }

              expectDispatch
                  (validate allow stpNode (ev "tab-btn-0" "click" []))
                  Clicked
                  "active step 0 child dispatches"

              match validate allow stpNode (ev "tab-btn-1" "click" []) with
              | Error(RejectReason.NodeUnavailable("tab-btn-1", _)) -> ()
              | other -> failtestf "expected NodeUnavailable inside inactive step 1, got %A" other

              // Closed Modal vs open Modal.
              let closedModal =
                  Fuaran.modal
                      "modal-gate"
                      { Defaults.modal<Msg> with
                          Open = Binding.Static(Some false)
                          Children = [ btn0 ] }

              match validate allow closedModal (ev "tab-btn-0" "click" []) with
              | Error(RejectReason.NodeUnavailable("tab-btn-0", _)) -> ()
              | other -> failtestf "expected NodeUnavailable inside closed modal, got %A" other

              let openModal =
                  Fuaran.modal
                      "modal-gate"
                      { Defaults.modal<Msg> with
                          Open = Binding.Static(Some true)
                          Children = [ btn0 ] }

              expectDispatch
                  (validate allow openModal (ev "tab-btn-0" "click" []))
                  Clicked
                  "button inside open modal dispatches"

              // Node with visible=false and ancestor with visible=false.
              let hiddenBtn =
                  { btn0 with
                      Visible = Some(Binding.Static(Some false)) }

              match validate allow hiddenBtn (ev "tab-btn-0" "click" []) with
              | Error(RejectReason.NodeUnavailable("tab-btn-0", _)) -> ()
              | other -> failtestf "expected NodeUnavailable for visible=false button, got %A" other

              let hiddenParent =
                  { Fuaran.box
                        "hidden-box"
                        { Defaults.box<Msg> with
                            Children = [ btn0 ] } with
                      Visible = Some(Binding.Static(Some false)) }

              match validate allow hiddenParent (ev "tab-btn-0" "click" []) with
              | Error(RejectReason.NodeUnavailable("tab-btn-0", _)) -> ()
              | other -> failtestf "expected NodeUnavailable under visible=false ancestor, got %A" other

              let shownBtn =
                  { btn0 with
                      Visible = Some(Binding.Static(Some true)) }

              expectDispatch (validate allow shownBtn (ev "tab-btn-0" "click" [])) Clicked "visible=true dispatches"

              // FragmentDecl body is a zero-paint template, never directly shown.
              let fragDecl =
                  Fuaran.fragmentDecl
                      "frag-tpl"
                      { Defaults.fragmentDecl<Msg> with
                          Name = "card"
                          Body = btn0 }

              match validate allow fragDecl (ev "tab-btn-0" "click" []) with
              | Error(RejectReason.NodeUnavailable("tab-btn-0", detail)) ->
                  Expect.stringContains detail "fragment" "fragment declaration refusal names fragment"
              | other -> failtestf "expected NodeUnavailable inside FragmentDecl, got %A" other
          }

          test "Phase 3354: check order (existence -> shown -> enabled -> event -> payload -> policy)" {
              let hiddenDisabledBtn =
                  { Fuaran.button
                        "hd-btn"
                        { Defaults.button<Msg> with
                            OnClick = Some(Action.Dispatch Clicked)
                            Disabled = Some(Binding.Static(Some true)) } with
                      Visible = Some(Binding.Static(Some false)) }

              // Shown check runs before enabled and before illegitimate event.
              match validate deny hiddenDisabledBtn (ev "hd-btn" "change" []) with
              | Error(RejectReason.NodeUnavailable("hd-btn", detail)) ->
                  Expect.stringContains detail "hidden" "shown check wins over enabled and event checks"
              | other -> failtestf "expected NodeUnavailable (hidden) first, got %A" other

              // Enabled check runs before illegitimate event and before host policy.
              let disabledBtn =
                  Fuaran.button
                      "d-btn"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Clicked)
                          Disabled = Some(Binding.Static(Some true)) }

              match validate deny disabledBtn (ev "d-btn" "change" []) with
              | Error(RejectReason.NodeUnavailable("d-btn", detail)) ->
                  Expect.stringContains detail "disabled" "enabled check wins over illegitimate event and policy"
              | other -> failtestf "expected NodeUnavailable (disabled) before IllegitimateEvent, got %A" other

              // Describe carries node id and detail cleanly.
              let text =
                  RejectReason.describe (RejectReason.NodeUnavailable("d-btn", "control is disabled"))

              Expect.stringContains text "d-btn" "describe carries node id"
              Expect.stringContains text "disabled" "describe carries reason detail"
          }

          test
              "Phase 3341 (D118): Button.menu menuIndex resolves enabled items through CanDispatch and refuses disabled items and bare click on pure menu button" {
              let pureMenuTree =
                  Fuaran.menuButton
                      "menu-btn"
                      "More"
                      [ ButtonMenuItem.create "Run" (Action.Dispatch Clicked)
                        ButtonMenuItem.create "Locked" (Action.Dispatch Submitted)
                        |> ButtonMenuItem.withDisabled true ]

              // Bare click without menuIndex on pure menu button (OnClick = None) is rejected
              match validate allow pureMenuTree (ev "menu-btn" "click" []) with
              | Error(RejectReason.PayloadOutOfBounds("menu-btn", _)) -> ()
              | other -> failtestf "expected PayloadOutOfBounds on pure menu button without menuIndex, got %A" other

              // Enabled menu item resolves through CanDispatch
              expectDispatch
                  (validate allow pureMenuTree (ev "menu-btn" "click" [ "menuIndex", LiveValue.Num 0.0 ]))
                  Clicked
                  "menuIndex=0 dispatches first menu item"

              // Policy gate refuses menu item when CanDispatch denies
              match validate deny pureMenuTree (ev "menu-btn" "click" [ "menuIndex", LiveValue.Num 0.0 ]) with
              | Error(RejectReason.DispatchDenied("menu-btn", _)) -> ()
              | other -> failtestf "expected DispatchDenied when CanDispatch refuses menu item, got %A" other

              // Disabled menu item is rejected with NodeUnavailable before policy
              match validate allow pureMenuTree (ev "menu-btn" "click" [ "menuIndex", LiveValue.Num 1.0 ]) with
              | Error(RejectReason.NodeUnavailable("menu-btn", detail)) ->
                  Expect.stringContains detail "disabled" "disabled menu item rejected with NodeUnavailable"
              | other -> failtestf "expected NodeUnavailable on disabled menu item, got %A" other

              // Out-of-bounds menuIndex is rejected with PayloadOutOfBounds
              match validate allow pureMenuTree (ev "menu-btn" "click" [ "menuIndex", LiveValue.Num 5.0 ]) with
              | Error(RejectReason.PayloadOutOfBounds("menu-btn", _)) -> ()
              | other -> failtestf "expected PayloadOutOfBounds on out-of-range menuIndex, got %A" other
          } ]
