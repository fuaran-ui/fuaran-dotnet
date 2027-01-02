module Fuaran.UI.ServerDriven.Tests.NavigateBoundRoute

// ============================================================================
//  Phase 1536 — `Action.Navigate` over a `TextSource`, RESOLVED then GATED.
//
//  Why the server-driven tier and not the client renderer. `Render.runAction`
//  is `private` and the render path is Fable-only, so the client emission point
//  is not reachable from a .NET runner (the constraint `ActionInvocationClient`
//  records). `Driver.interpret` IS reachable, and it performs the identical
//  two-step: resolve the `TextSource` through the host's resolver, then apply
//  the egress policy to the RESOLVED string, then lower. So the ordering claim
//  is pinned here on the path where it can be executed, and the client arm is
//  the same shape read against the same helper.
//
//  Each test in the first list is written to GO RED under the swapped order —
//  gate first, resolve second — and the file says at each one how. That is not
//  decoration: an assertion that only fails when the feature is absent
//  entirely would pass against a host that checked the template and navigated
//  to the value, which is the exact defect this phase exists to prevent.
// ============================================================================

open Expecto
open Fuaran.Core
open Fuaran.ClientEffects
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Driver
open Fuaran.UI.ServerDriven.Navigation
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.Renderer

type private Msg = Noop

let private boundRoute: Action<Msg> =
    Action.Navigate(TextSource.Bound(Binding.State("route", None)), NavigateTarget.Self)

/// One button carrying the action under test. `interpret` is private, so the
/// action is reached through `step` — the same entry point a real connection
/// uses, which is the stronger place to assert from anyway.
let private viewOf (action: Action<Msg>) (_: int) : Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children =
                [ Fuaran.button
                      "nav"
                      { Defaults.button<Msg> with
                          OnClick = Some(action) } ] }

/// A `DriverServices` whose `ResolveText` reads the supplied State map — the
/// same wiring a real host performs from its render context.
let private servicesWithState (state: (string * obj) list) =
    let sources =
        { BindingResolver.empty with
            State = Map.ofList state }

    { DriverServices.createPermissive (fun (n: Node<Msg>) -> $"<f id='{n.Id}'/>") with
        ResolveText = BindingResolver.resolveTextSource sources }

let private click: LiveEvent =
    { ConnId = "c1"
      NodeId = "nav"
      Event = "click"
      Payload = Map.empty
      LastSeq = 0 }

/// Dispatch the action through a one-step session and return its effects.
let private effectsOf (state: (string * obj) list) (action: Action<Msg>) =
    let session =
        init (servicesWithState state) (fun (_: Msg) (m: int) -> m) (viewOf action) 0

    let _, out = step session click
    out.Effects

[<Tests>]
let tests =
    testList
        "Phase 1536 — Action.Navigate resolves before it is gated"
        [ test "a bound route resolving to a javascript: URL is REFUSED on the resolved value" {
              // The declaration is a `Bound` binding; the VALUE is the hostile
              // string. Gate-then-resolve would judge something that is not a
              // URL at all, find nothing to refuse, and then hand the shim
              // `javascript:alert(1)` — so this assertion goes red under the
              // swap even though the policy here is `createPermissive`, which
              // permits every destination it is ASKED about. The scheme floor
              // is not a policy knob; it refuses this string under any policy,
              // which is precisely why it must be shown the string.
              let effects = effectsOf [ "route", box "javascript:alert(1)" |> nonNull ] boundRoute
              Expect.isEmpty effects "no navigation effect crosses to the shim"
          }

          test "a bound route resolving to a safe path lowers the RESOLVED value, not the declaration" {
              // The mirror of the test above, and the half that stops the
              // refusal being achieved by refusing everything. It also pins
              // WHICH string crosses: a host that lowered the declaration would
              // ship the encoded binding, and a host that lowered the template
              // would ship an empty route.
              let effects = effectsOf [ "route", box "/orders/42" |> nonNull ] boundRoute

              Expect.equal
                  effects
                  [ ClientEffect.Navigate("/orders/42", Fuaran.ClientEffects.NavigateTarget.Self) ]
                  "the resolved destination is what crosses"
          }

          test "a bound route whose source is absent navigates NOWHERE" {
              // `resolveTextSource` renders an unresolved binding as the empty
              // string, which is right for a LABEL and wrong for a destination:
              // `location.href = ""` reloads the current document with its query
              // and fragment stripped. A host that lowered it would perform a
              // navigation the author never asked for.
              let effects = effectsOf [] boundRoute
              Expect.isEmpty effects "an unresolved route is not a destination"
          }

          test "a literal route is unchanged by the widening, and its target rides only when Blank" {
              let self =
                  effectsOf [] (Action.Navigate(TextSource.Literal "/docs", NavigateTarget.Self))

              let blank =
                  effectsOf [] (Action.Navigate(TextSource.Literal "/docs", NavigateTarget.Blank))

              Expect.equal
                  self
                  [ ClientEffect.Navigate("/docs", Fuaran.ClientEffects.NavigateTarget.Self) ]
                  "literal route, current context"

              Expect.equal
                  blank
                  [ ClientEffect.Navigate("/docs", Fuaran.ClientEffects.NavigateTarget.Blank) ]
                  "literal route, new context"
          }

          test "the Blank target reaches the shim as a member, and Self does not" {
              // The omit-at-default rule on the EFFECT channel, which is a
              // different wire from the document's. A shim written before this
              // phase keeps receiving byte-identical instructions for the case
              // it already handled.
              Expect.equal
                  (ClientEffect.encode (ClientEffect.Navigate("/docs", Fuaran.ClientEffects.NavigateTarget.Self)))
                  """{"kind":"Navigate","route":"/docs"}"""
                  "Self is omitted — the pre-1536 bytes"

              Expect.equal
                  (ClientEffect.encode (ClientEffect.Navigate("/docs", Fuaran.ClientEffects.NavigateTarget.Blank)))
                  """{"kind":"Navigate","route":"/docs","target":"Blank"}"""
                  "Blank rides"
          }

          // ─── The recorded invocation ──────────────────────────────────────
          test "the recorded description of a bound route discloses no binding argument" {
              // Phase 889's record describes the action as DECLARED, because no
              // resolver is in scope where it is built. A literal route is
              // scrubbed to its path exactly as before; a bound one prints
              // `<bound>` rather than the binding's spelling, whose arguments
              // (an i18n arg bag, say) can carry user data.
              Expect.equal
                  (Fuaran.UI.Ops.ActionInvocation.ActionInvocation.describe (
                      Action.Navigate(TextSource.Literal "/orders/42?email=a@b.c#tok", NavigateTarget.Self): Action<Msg>
                  ))
                  "Navigate(/orders/42)"
                  "a literal route keeps its pre-1536 scrubbed description"

              Expect.equal
                  (Fuaran.UI.Ops.ActionInvocation.ActionInvocation.describe (boundRoute: Action<Msg>))
                  "Navigate(<bound>)"
                  "a bound route names no binding argument"
          }

          // ─── The analysis walk ────────────────────────────────────────────
          test "a bound route is COUNTED as a binding use of the tree" {
              // `usesOfAction` is what a consumption rule reasons from, and a
              // rule reasoning from the absence of this use would be reasoning
              // from a surface the walk never looked at.
              let uses = BindingWalk.usesOfAction (boundRoute: Action<Msg>)
              Expect.equal (List.length uses) 1 "the route's binding is one use"
          }

          test "the in-place navigation shortcut declines a Blank target" {
              // Swapping this session's tree for a navigation that opens a
              // DIFFERENT context would be wrong twice over: the reader would
              // see this page change AND get a new one. It is declined for the
              // shortcut, not dropped — the ordinary path lowers the effect.
              let effects =
                  effectsOf [] (Action.Navigate(TextSource.Literal "/elsewhere", NavigateTarget.Blank))

              Expect.equal
                  effects
                  [ ClientEffect.Navigate("/elsewhere", Fuaran.ClientEffects.NavigateTarget.Blank) ]
                  "a Blank navigation lowers as an effect"
          } ]

[<Tests>]
let routingPolicyTests =
    let ordersTree: Node<Msg> =
        Fuaran.dashboard
            "root"
            { Defaults.dashboard<Msg> with
                Children = [ Fuaran.markdown "title" "Order 42" ] }

    let adminTree: Node<Msg> =
        Fuaran.dashboard
            "root"
            { Defaults.dashboard<Msg> with
                Children = [ Fuaran.markdown "title" "Admin" ] }

    let popstate route : LiveEvent =
        { ConnId = "c1"
          NodeId = ""
          Event = "popstate"
          Payload = Map.ofList [ "route", LiveValue.Str route ]
          LastSeq = 0 }

    let denyAdmin (action: Action<Msg>) : bool =
        match action with
        | Action.Navigate(TextSource.Literal route, _) -> not (route.StartsWith "/admin")
        | _ -> true

    testList
        "Phase 3355 — bound route and popstate share validation and CanDispatch in stepWithRouting"
        [ test "a bound route resolving to javascript: under stepWithRouting never reaches CanDispatch or resolver" {
              let mutable gateCalls = 0
              let mutable resolverCalls = 0

              let resolver: RouteResolver<Msg> =
                  fun _ ->
                      resolverCalls <- resolverCalls + 1
                      None

              let services =
                  { servicesWithState [ "route", box "javascript:alert(1)" |> nonNull ] with
                      CanDispatch =
                          fun _ ->
                              gateCalls <- gateCalls + 1
                              true }

              let session = init services (fun (_: Msg) (m: int) -> m) (viewOf boundRoute) 0

              let _, out = stepWithRouting resolver Driver.step session click
              Expect.isEmpty out.Effects "no navigation effect emitted for hostile bound route"
              Expect.equal gateCalls 0 "CanDispatch is not asked for an unsafe resolved route"
              Expect.equal resolverCalls 0 "resolver is never called for an unsafe resolved route"
          }

          test "a bound route resolving to a policy-refused route is refused identically to popstate" {
              let resolved = ResizeArray<string>()

              let resolver: RouteResolver<Msg> =
                  fun r ->
                      resolved.Add r

                      match r with
                      | "/orders/42" -> Some ordersTree
                      | "/admin" -> Some adminTree
                      | _ -> None

              let services =
                  { servicesWithState [ "route", box "/admin" |> nonNull ] with
                      CanDispatch = denyAdmin }

              let session = init services (fun (_: Msg) (m: int) -> m) (viewOf boundRoute) 0

              let sAct, actOut = stepWithRouting resolver Driver.step session click
              let sPop, popOut = stepWithRouting resolver Driver.step session (popstate "/admin")

              Expect.isEmpty resolved "neither bound Action.Navigate nor popstate calls resolver on a refused route"

              Expect.equal
                  (CanonicalJson.encodeNode sAct.Tree)
                  (CanonicalJson.encodeNode session.Tree)
                  "bound action leaves tree unchanged"

              Expect.equal
                  (CanonicalJson.encodeNode sPop.Tree)
                  (CanonicalJson.encodeNode session.Tree)
                  "popstate leaves tree unchanged"

              Expect.isEmpty actOut.Effects "bound action emits no effects"
              Expect.isEmpty popOut.Effects "popstate emits no effects"

              match actOut.Rejected, popOut.Rejected with
              | Some(RejectReason.DispatchDenied("nav", "Navigate(/admin)")),
                Some(RejectReason.DispatchDenied("", "Navigate(/admin)")) -> ()
              | other -> failtestf "expected matching DispatchDenied on both paths, got %A" other
          }

          test "a bound route resolving to an allowed route swaps in place on both Action.Navigate and popstate" {
              let resolver: RouteResolver<Msg> =
                  function
                  | "/orders/42" -> Some ordersTree
                  | _ -> None

              let services =
                  { servicesWithState [ "route", box "/orders/42" |> nonNull ] with
                      CanDispatch = denyAdmin }

              let session = init services (fun (_: Msg) (m: int) -> m) (viewOf boundRoute) 0

              let sAct, actOut = stepWithRouting resolver Driver.step session click

              let sPop, popOut =
                  stepWithRouting resolver Driver.step session (popstate "/orders/42")

              Expect.equal
                  (CanonicalJson.encodeNode sAct.Tree)
                  (CanonicalJson.encodeNode ordersTree)
                  "bound Navigate swaps to /orders/42"

              Expect.equal actOut.Effects [ ClientEffect.PushState "/orders/42" ] "bound Navigate emits PushState"
              Expect.isNone actOut.Rejected "bound Navigate is admitted"

              Expect.equal
                  (CanonicalJson.encodeNode sPop.Tree)
                  (CanonicalJson.encodeNode ordersTree)
                  "popstate swaps to /orders/42"

              Expect.isEmpty popOut.Effects "popstate does not emit PushState"
              Expect.isNone popOut.Rejected "popstate is admitted"
          } ]
