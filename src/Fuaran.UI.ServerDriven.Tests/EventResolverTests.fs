module Fuaran.UI.ServerDriven.Tests.EventResolverTests

// Phase 1152 — `Action.Dispatch` carries the IDL's `inProcessOnly` marking
// (FS0044 at every mention); file-scoped for the reason `DriverTests` gives:
// the mentions sit inside `testList` expressions.
#nowarn "44"

// ─── Phase 3118: the event resolver is public ───────────────────────────────
//
// `Driver.resolveEvent` turns one untrusted inbound event into the messages a
// host folds through its own `update`, without stepping a session. It is
// `Driver.step`'s own body, so every test here holds it to what `step` does:
// the same rejection, the same record, and — for a table of events — messages
// that, folded by hand, give the model `step` gives.

open Expecto
open Fuaran.ClientEffects
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops.ActionInvocation
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver

type Msg =
    | Inc
    | Add of int
    | Noop

let private update (msg: Msg) (m: int) : int =
    match msg with
    | Inc -> m + 1
    | Add n -> m + n
    | Noop -> m

let private view (m: int) : Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children =
                [ Fuaran.button
                      "inc"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Inc) }
                  Fuaran.markdown "count" (string m)
                  Fuaran.button
                      "chain"
                      { Defaults.button<Msg> with
                          OnClick =
                              Some(Action.Chain [ Action.Dispatch Inc; Action.Dispatch(Add 10); Action.Dispatch Inc ]) }
                  Fuaran.button
                      "nav"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Navigate(TextSource.Literal "/next", NavigateTarget.Self)) }
                  Fuaran.button
                      "nav-then-inc"
                      { Defaults.button<Msg> with
                          OnClick =
                              Some(
                                  Action.Chain
                                      [ Action.Navigate(TextSource.Literal "/next", NavigateTarget.Self)
                                        Action.Dispatch Inc ]
                              ) }
                  Fuaran.button
                      "ask"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Confirm(TextSource.Literal "Add five?", Action.Dispatch(Add 5), None)) } ] }

let private stubRender (n: Node<Msg>) : string = $"<f id='{n.Id}'/>"

let private ev nodeId event : LiveEvent =
    { ConnId = "c1"
      NodeId = nodeId
      Event = event
      Payload = Map.empty
      LastSeq = 0 }

let private services () : DriverServices<Msg> =
    DriverServices.createPermissive stubRender

/// Services that record through `collector` and put every action to `gate`.
let private recording (gate: Action<Msg> -> bool) (collector: ActionInvocationSink.Collector) : DriverServices<Msg> =
    { services () with
        CanDispatch = gate
        ActionRecording =
            Some
                { Sink = collector :> IActionInvocationSink
                  CorrelationContext = fun () -> Map.ofList [ ActionInvocation.interactionIdKey, "turn-1" ] } }

let private answer (accepted: bool) : LiveEvent =
    { ev "ask" "click" with
        Payload =
            Map.ofList
                [ ConfirmAnswer.TokenKey, LiveValue.Str(ConfirmPath.token "ask" ConfirmPath.root)
                  ConfirmAnswer.AcceptedKey, LiveValue.Bool accepted ] }

/// One record reduced to what a gesture's record says about it.
let private recordOf (r: ActionInvocation) = r.Action, r.NodeId, r.Event, r.Outcome

[<Tests>]
let tests =
    testList
        "Phase 3118 — Driver.resolveEvent, the public event resolver"
        [ test "a click resolves to its message" {
              match resolveEvent (services ()) (view 0) (ev "inc" "click") with
              | Ok resolution ->
                  Expect.equal resolution.Messages [ Inc ] "the button's message"
                  Expect.isEmpty resolution.Effects "no client effect"
              | Error reason -> failtestf "expected the click to resolve, got %A" reason
          }

          test "a chain resolves to its messages in order" {
              match resolveEvent (services ()) (view 0) (ev "chain" "click") with
              | Ok resolution -> Expect.equal resolution.Messages [ Inc; Add 10; Inc ] "the chain's order"
              | Error reason -> failtestf "expected the chain to resolve, got %A" reason
          }

          test "a forged node id is rejected with the reason step gives" {
              let forged = ev "ghost" "click"
              let _, out = step (init (services ()) update view 0) forged

              Expect.equal
                  (resolveEvent (services ()) (view 0) forged)
                  (Error(RejectReason.UnknownNode "ghost"))
                  "unknown node"

              Expect.equal out.Rejected (Some(RejectReason.UnknownNode "ghost")) "step gives the same reason"
          }

          test "an event the node's kind does not take is rejected with the reason step gives" {
              let wrongEvent = ev "inc" "change"
              let _, out = step (init (services ()) update view 0) wrongEvent

              match resolveEvent (services ()) (view 0) wrongEvent with
              | Error(RejectReason.IllegitimateEvent("inc", "change", _) as reason) ->
                  Expect.equal out.Rejected (Some reason) "step gives the same reason"
              | other -> failtestf "expected IllegitimateEvent, got %A" other
          }

          test "a denied CanDispatch rejects, and records exactly as step does" {
              let resolverRecords = ActionInvocationSink.Collector()
              let stepRecords = ActionInvocationSink.Collector()
              let deny = fun (_: Action<Msg>) -> false

              let resolved =
                  resolveEvent (recording deny resolverRecords) (view 0) (ev "inc" "click")

              let _, out =
                  step (init (recording deny stepRecords) update view 0) (ev "inc" "click")

              match resolved with
              | Error(RejectReason.DispatchDenied("inc", _) as reason) ->
                  Expect.equal out.Rejected (Some reason) "step gives the same reason"
              | other -> failtestf "expected DispatchDenied, got %A" other

              match resolverRecords.Recorded with
              | [ r ] ->
                  match r.Outcome with
                  | ActionOutcome.Denied _ -> ()
                  | other -> failtestf "expected a Denied record, got %A" other
              | other -> failtestf "expected exactly one record, got %A" other

              Expect.equal
                  (resolverRecords.Recorded |> List.map recordOf)
                  (stepRecords.Recorded |> List.map recordOf)
                  "the same record step makes"
          }

          test "an admitted event records one Dispatched invocation, as step does" {
              let resolverRecords = ActionInvocationSink.Collector()
              let stepRecords = ActionInvocationSink.Collector()
              let allow = fun (_: Action<Msg>) -> true

              resolveEvent (recording allow resolverRecords) (view 0) (ev "chain" "click")
              |> ignore

              step (init (recording allow stepRecords) update view 0) (ev "chain" "click")
              |> ignore

              Expect.equal
                  (resolverRecords.Recorded |> List.map recordOf)
                  [ "Chain", Some "chain", Some "click", ActionOutcome.Dispatched ]
                  "one record for the one gesture"

              Expect.equal
                  (resolverRecords.Recorded |> List.map recordOf)
                  (stepRecords.Recorded |> List.map recordOf)
                  "the same record step makes"
          }

          test "an action carrying a client effect returns it" {
              match resolveEvent (services ()) (view 0) (ev "nav-then-inc" "click") with
              | Ok resolution ->
                  Expect.equal resolution.Messages [ Inc ] "the message beside the effect"

                  Expect.equal
                      resolution.Effects
                      [ ClientEffect.Navigate("/next", Fuaran.ClientEffects.NavigateTarget.Self) ]
                      "the navigation is the client's"
              | Error reason -> failtestf "expected the event to resolve, got %A" reason
          }

          test "a confirm answer's continuation is gated on its own" {
              let denyAdds =
                  { services () with
                      CanDispatch =
                          function
                          | Action.Dispatch(Add _) -> false
                          | _ -> true }

              match resolveEvent denyAdds (view 0) (answer true) with
              | Error(RejectReason.DispatchDenied("ask", _)) -> ()
              | other -> failtestf "expected the continuation to be denied, got %A" other
          }

          test "a throwing host closure is recorded as Failed and re-raised" {
              let collector = ActionInvocationSink.Collector()

              let throwing =
                  { recording (fun _ -> true) collector with
                      ResolveText = fun _ -> failwith "resolver down" }

              Expect.throws
                  (fun () -> resolveEvent throwing (view 0) (ev "nav" "click") |> ignore)
                  "the throw reaches the caller"

              match collector.Recorded with
              | [ r ] ->
                  match r.Outcome with
                  | ActionOutcome.Failed message -> Expect.stringContains message "resolver down" "the failure's text"
                  | other -> failtestf "expected a Failed record, got %A" other
              | other -> failtestf "expected exactly one record, got %A" other
          }

          // The table: for each event, the messages the resolver returns, folded by
          // hand through `update`, give the model `step` gives; and the effects and
          // the rejection are step's. A rejected event folds nothing.
          testList
              "folded by hand, the messages give the session step gives"
              [ for name, event in
                    [ "a click", ev "inc" "click"
                      "a chain", ev "chain" "click"
                      "a navigation", ev "nav" "click"
                      "a navigation beside a message", ev "nav-then-inc" "click"
                      "a confirm ask", ev "ask" "click"
                      "a confirm answered yes", answer true
                      "a confirm answered no", answer false
                      "a forged node", ev "ghost" "click"
                      "an illegitimate event", ev "count" "click" ] ->
                    test name {
                        for start in [ 0; 7 ] do
                            let stepped, out = step (init (services ()) update view start) event

                            match resolveEvent (services ()) (view start) event with
                            | Ok resolution ->
                                let folded = resolution.Messages |> List.fold (fun m msg -> update msg m) start
                                Expect.equal folded stepped.Model $"the model from {start}"
                                Expect.equal resolution.Effects out.Effects "the effects"
                                Expect.isNone out.Rejected "step admitted it too"
                            | Error reason ->
                                Expect.equal stepped.Model start "step changed nothing"
                                Expect.equal out.Rejected (Some reason) "step rejected it with the same reason"
                    } ] ]
