module Fuaran.UI.ServerDriven.Tests.NavigationTests

// Phase 1152 — `Action.Dispatch` carries the IDL's `inProcessOnly` marking, which
// the generator renders as `[<Obsolete(…, false)>]`: FS0044 at every mention, and
// an error under this repo's `TreatWarningsAsErrors`. File-scoped rather than
// per-declaration because the mentions sit INSIDE `testList` expressions, where a
// lexical directive cannot be placed — this is the tightest form the file can
// express. A suite is not an authoring surface: these uses exist to PIN the marked
// case's behaviour, which is the one use the marking is not addressed to.
#nowarn "44"

// ─── Phase 157 (Wave 18): server-driven navigation + routing ──────────────────
//
// Two modes, selected by the host route table (`RouteResolver`): a known route
// swaps the tree IN PLACE (diff + patch + history.pushState); an unknown route
// falls through to a FULL RELOAD (ClientEffect.Navigate — the browser loads the
// URL, the server SSRs it fresh). `popstate` swaps the tree back without pushing
// state. Routing stays host-owned; the language tier ships the mechanism only.

open Expecto
open Fuaran.ClientEffects
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver
open Fuaran.UI.ServerDriven.Navigation

type Msg = Bump

type Model = int

let private update Bump (m: Model) : Model = m + 1

let private navButton id route =
    Fuaran.button
        id
        { Defaults.button<Msg> with
            OnClick = Some(Action.Navigate(TextSource.Literal route, NavigateTarget.Self)) }

let private homeTree: Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children =
                [ Fuaran.markdown "title" "Home"
                  navButton "go-about" "/about"
                  navButton "go-missing" "/missing"
                  Fuaran.button
                      "bump"
                      { Defaults.button<Msg> with
                          OnClick = Some(Action.Dispatch Bump) } ] }

let private aboutTree: Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children = [ Fuaran.markdown "title" "About"; navButton "go-home" "/home" ] }

let private resolver: RouteResolver<Msg> =
    function
    | "/home" -> Some homeTree
    | "/about" -> Some aboutTree
    | _ -> None

let private view (_: Model) : Node<Msg> = homeTree

let private stubRender (n: Node<Msg>) : string =
    let s = n.Id
    $"<f id='{s}'/>"

let private canon (n: Node<Msg>) : string = CanonicalJson.encodeNode n

let private clickEv nodeId : LiveEvent =
    { ConnId = "c"
      NodeId = nodeId
      Event = "click"
      Payload = Map.empty
      LastSeq = 0 }

let private popstateEv route : LiveEvent =
    { ConnId = "c"
      NodeId = "root"
      Event = "popstate"
      Payload = Map.ofList [ "route", LiveValue.Str route ]
      LastSeq = 0 }

let private session () =
    init (DriverServices.createPermissive stubRender) update view 0

[<Tests>]
let tests =
    testList
        "Navigation + routing (Phase 157)"
        [ test "resolveNav swaps in place + pushes state for a known route" {
              match resolveNav stubRender resolver homeTree true "/about" with
              | InPlace(newTree, ops, patches, effects) ->
                  Expect.equal (canon newTree) (canon aboutTree) "swapped to the about tree"
                  Expect.isNonEmpty ops "the home→about diff produced ops"
                  Expect.isNonEmpty patches "the diff lowered to patches"
                  Expect.equal effects [ ClientEffect.PushState "/about" ] "URL synced via pushState"
              | FullReload _ -> failtest "expected an in-place swap for a known route"
          }

          test "resolveNav full-reloads an unknown route" {
              match resolveNav stubRender resolver homeTree true "/missing" with
              | FullReload route -> Expect.equal route "/missing" "unknown route → full reload"
              | InPlace _ -> failtest "expected a full reload for an unknown route"
          }

          test "resolveNav on a popstate swaps without pushing state" {
              match resolveNav stubRender resolver homeTree false "/about" with
              | InPlace(_, _, _, effects) -> Expect.isEmpty effects "no pushState on a back/forward"
              | FullReload _ -> failtest "expected an in-place swap"
          }

          test "firstPaintTree resolves a deep-linked route for SSR first paint" {
              Expect.equal
                  (firstPaintTree resolver "/about" |> Option.map canon)
                  (Some(canon aboutTree))
                  "a direct hit on /about resolves its tree for full SSR"

              Expect.isNone (firstPaintTree resolver "/missing") "an unknown deep link resolves to None (host 404)"
          }

          test "stepWithRouting swaps in place on a Navigate to a known route" {
              let noFallback _ _ =
                  failtest "fallback should not run for a nav event"

              let s2, out = stepWithRouting resolver noFallback (session ()) (clickEv "go-about")

              Expect.equal (canon s2.Tree) (canon aboutTree) "session tree swapped to /about"
              Expect.equal out.Effects [ ClientEffect.PushState "/about" ] "pushState emitted"
              Expect.isNonEmpty out.Patches "the swap produced patches"
          }

          test "stepWithRouting full-reloads a Navigate to an unknown route" {
              let noFallback _ _ =
                  failtest "fallback should not run for a nav event"

              let s2, out =
                  stepWithRouting resolver noFallback (session ()) (clickEv "go-missing")

              Expect.equal (canon s2.Tree) (canon homeTree) "session tree unchanged on a full reload"

              Expect.equal
                  out.Effects
                  [ ClientEffect.Navigate("/missing", Fuaran.ClientEffects.NavigateTarget.Self) ]
                  "full-reload navigate emitted"
          }

          test "stepWithRouting swaps on a popstate without pushing state" {
              let noFallback _ _ =
                  failtest "fallback should not run for a popstate"

              let s2, out = stepWithRouting resolver noFallback (session ()) (popstateEv "/about")

              Expect.equal (canon s2.Tree) (canon aboutTree) "tree swapped to the popped route"
              Expect.isEmpty out.Effects "no pushState on a popstate"
          }

          test "stepWithRouting delegates a non-nav event to the fallback" {
              let mutable called = false

              let fallback s _ =
                  called <- true

                  s,
                  { Patches = []
                    Effects = []
                    Rejected = None }

              stepWithRouting resolver fallback (session ()) (clickEv "bump") |> ignore
              Expect.isTrue called "a non-nav (Dispatch) event flowed through the fallback step"
          }

          test "RemoteSession.EnableRouting drives navigation through the channel" {
              let channel = InMemoryChannel()
              let conn = RemoteSession("c", session (), channel)
              conn.EnableRouting resolver

              channel.Send(clickEv "go-about")

              Expect.equal (canon conn.Tree) (canon aboutTree) "connection swapped to /about"

              // Phase 3271 (D116 (d)): view patches travel as Frame.Patch and
              // client effects travel separately via Session.Effect so resync
              // never replays PushState.
              match channel.Pushed with
              | [ patchFrame; effectFrame ] ->
                  Expect.isNonEmpty patchFrame.Patches "in-place swap patches pushed"
                  Expect.isEmpty patchFrame.Effects "patch frame carries no client effect"
                  Expect.isEmpty effectFrame.Patches "effect frame carries no patches"
                  Expect.equal effectFrame.Effects [ ClientEffect.PushState "/about" ] "pushState effect frame pushed"
              | other -> failtestf "expected separated patch and effect frames, got %A" other
          }

          test "ClientEffect.PushState encodes to tagged camelCase JSON" {
              Expect.equal
                  (ClientEffect.encode (ClientEffect.PushState "/reports/2026"))
                  """{"kind":"PushState","route":"/reports/2026"}"""
                  "PushState wire shape"
          } ]

// ─── Phase 3355: popstate passes destination check and CanDispatch like any navigation ─

let private adminTree: Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children = [ Fuaran.markdown "title" "Admin" ] }

let private policyTree: Node<Msg> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<Msg> with
            Children =
                [ Fuaran.markdown "title" "Home"
                  navButton "go-about" "/about"
                  navButton "go-admin" "/admin"
                  navButton "go-unsafe" "javascript:alert(1)"
                  navButton "go-remote" "https://evil.example/steal" ] }

let private denyAdminPolicy (action: Action<Msg>) : bool =
    match action with
    | Action.Navigate(TextSource.Literal route, _) -> not (route.StartsWith "/admin")
    | _ -> true

let private sessionWith (services: DriverServices<Msg>) (tree: Node<Msg>) = init services update (fun _ -> tree) 0

[<Tests>]
let popstatePolicyTests =
    testList
        "Phase 3355 — popstate passes route validation and host CanDispatch policy"
        [ test
              "a policy-refused route is refused on both popstate and dispatched Action.Navigate without calling resolver" {
              let resolvedRoutes = ResizeArray<string>()

              let trackingResolver: RouteResolver<Msg> =
                  fun r ->
                      resolvedRoutes.Add r

                      match r with
                      | "/about" -> Some aboutTree
                      | "/admin" -> Some adminTree
                      | _ -> None

              let services =
                  { DriverServices.createPermissive stubRender with
                      CanDispatch = denyAdminPolicy }

              let s0 = sessionWith services policyTree

              let noFallback _ _ =
                  failtest "fallback should not run for a policy-refused navigation"

              let sPop, popOut =
                  stepWithRouting trackingResolver noFallback s0 (popstateEv "/admin")

              Expect.isEmpty resolvedRoutes "popstate must not call resolver for a policy-refused route"
              Expect.equal (canon sPop.Tree) (canon policyTree) "popstate leaves tree unchanged on refusal"
              Expect.isEmpty popOut.Patches "popstate emits no patches on refusal"
              Expect.isEmpty popOut.Effects "popstate emits no effects on refusal"

              match popOut.Rejected with
              | Some(RejectReason.DispatchDenied(_, desc)) ->
                  Expect.equal desc "Navigate(/admin)" "popstate refusal names the scrubbed Navigate action"
              | other -> failtestf "expected DispatchDenied for refused popstate, got %A" other

              let sAct, actOut =
                  stepWithRouting trackingResolver noFallback s0 (clickEv "go-admin")

              Expect.isEmpty resolvedRoutes "dispatched Navigate must not call resolver for a policy-refused route"
              Expect.equal (canon sAct.Tree) (canon policyTree) "dispatched Navigate leaves tree unchanged on refusal"
              Expect.isEmpty actOut.Patches "dispatched Navigate emits no patches on refusal"
              Expect.isEmpty actOut.Effects "dispatched Navigate emits no effects on refusal"

              match actOut.Rejected with
              | Some(RejectReason.DispatchDenied("go-admin", desc)) ->
                  Expect.equal desc "Navigate(/admin)" "dispatched Navigate refusal names the scrubbed Navigate action"
              | other -> failtestf "expected DispatchDenied for refused Action.Navigate, got %A" other
          }

          test
              "a policy-refused popstate and dispatched Action.Navigate both fire OnReject and push no frame on RemoteSession" {
              let resolverCalls = ResizeArray<string>()
              let rejects = ResizeArray<RejectReason>()

              let trackingResolver: RouteResolver<Msg> =
                  fun r ->
                      resolverCalls.Add r

                      match r with
                      | "/admin" -> Some adminTree
                      | _ -> None

              let services =
                  { DriverServices.createPermissive stubRender with
                      CanDispatch = denyAdminPolicy
                      OnReject = rejects.Add }

              let channel = InMemoryChannel()
              let conn = RemoteSession("c", sessionWith services policyTree, channel)
              conn.EnableRouting trackingResolver

              channel.Send(popstateEv "/admin")
              channel.Send(clickEv "go-admin")

              Expect.isEmpty resolverCalls "resolver is never called on either refused path"
              Expect.isEmpty channel.Pushed "no frame is pushed on either refused path"
              Expect.equal (canon conn.Tree) (canon policyTree) "session tree is unchanged"
              Expect.equal rejects.Count 2 "OnReject fired for both popstate and dispatched Action.Navigate"

              for r in rejects do
                  match r with
                  | RejectReason.DispatchDenied(_, desc) ->
                      Expect.equal desc "Navigate(/admin)" "both OnReject reasons carry the same Navigate description"
                  | other -> failtestf "expected DispatchDenied on OnReject, got %A" other
          }

          test "a policy-allowed route resolves on both popstate and dispatched Action.Navigate" {
              let resolvedRoutes = ResizeArray<string>()

              let trackingResolver: RouteResolver<Msg> =
                  fun r ->
                      resolvedRoutes.Add r

                      match r with
                      | "/about" -> Some aboutTree
                      | "/admin" -> Some adminTree
                      | _ -> None

              let services =
                  { DriverServices.createPermissive stubRender with
                      CanDispatch = denyAdminPolicy }

              let s0 = sessionWith services policyTree

              let noFallback _ _ =
                  failtest "fallback should not run for an allowed navigation"

              let sPop, popOut =
                  stepWithRouting trackingResolver noFallback s0 (popstateEv "/about")

              Expect.equal (canon sPop.Tree) (canon aboutTree) "popstate swaps to allowed route"
              Expect.isEmpty popOut.Effects "popstate does not pushState"
              Expect.isNone popOut.Rejected "popstate is not rejected"

              let sAct, actOut =
                  stepWithRouting trackingResolver noFallback s0 (clickEv "go-about")

              Expect.equal (canon sAct.Tree) (canon aboutTree) "dispatched Navigate swaps to allowed route"
              Expect.equal actOut.Effects [ ClientEffect.PushState "/about" ] "dispatched Navigate emits PushState"
              Expect.isNone actOut.Rejected "dispatched Navigate is not rejected"

              Expect.equal (List.ofSeq resolvedRoutes) [ "/about"; "/about" ] "resolver called once per allowed path"
          }

          test "default-deny DriverServices.create refuses popstate without calling resolver" {
              let mutable resolverCalled = false

              let trackingResolver: RouteResolver<Msg> =
                  fun _ ->
                      resolverCalled <- true
                      Some aboutTree

              let s0 = sessionWith (DriverServices.create stubRender) policyTree

              let noFallback _ _ =
                  failtest "fallback should not run for a refused popstate"

              let s2, out = stepWithRouting trackingResolver noFallback s0 (popstateEv "/about")

              Expect.isFalse resolverCalled "default-deny gate stops popstate before resolver"
              Expect.equal (canon s2.Tree) (canon policyTree) "tree unchanged"
              Expect.isEmpty out.Effects "no effects"

              match out.Rejected with
              | Some(RejectReason.DispatchDenied(_, "Navigate(/about)")) -> ()
              | other -> failtestf "expected DispatchDenied for default-deny popstate, got %A" other
          }

          test
              "an unsafe route and an undeclared egress origin are refused before CanDispatch and resolver on both paths" {
              let mutable gateCalls = 0
              let mutable resolverCalls = 0

              let trackingResolver: RouteResolver<Msg> =
                  fun _ ->
                      resolverCalls <- resolverCalls + 1
                      None

              let services =
                  { DriverServices.createPermissive stubRender with
                      EgressPolicy = Fuaran.UI.Renderer.Sanitize.denyNonLocalEgress
                      CanDispatch =
                          fun _ ->
                              gateCalls <- gateCalls + 1
                              true }

              let s0 = sessionWith services policyTree

              let noFallback _ _ =
                  failtest "fallback should not run for an unsafe or egress-denied route"

              for ev in
                  [ popstateEv "javascript:alert(1)"
                    clickEv "go-unsafe"
                    popstateEv "https://evil.example/steal"
                    clickEv "go-remote" ] do
                  let s2, out = stepWithRouting trackingResolver noFallback s0 ev

                  Expect.equal
                      (canon s2.Tree)
                      (canon policyTree)
                      (sprintf "tree unchanged for %s/%s" ev.Event ev.NodeId)

                  Expect.isEmpty out.Patches (sprintf "no patches for %s/%s" ev.Event ev.NodeId)
                  Expect.isEmpty out.Effects (sprintf "no effects for %s/%s" ev.Event ev.NodeId)

              Expect.equal gateCalls 0 "CanDispatch must not be called for unsafe or egress-denied routes"
              Expect.equal resolverCalls 0 "resolver must not be called for unsafe or egress-denied routes"
          }

          test "a refused popstate scrubs its query string in DispatchDenied" {
              let services =
                  { DriverServices.createPermissive stubRender with
                      CanDispatch = denyAdminPolicy }

              let s0 = sessionWith services policyTree

              let _, out =
                  stepWithRouting resolver Driver.step s0 (popstateEv "/admin?token=secret#frag")

              match out.Rejected with
              | Some(RejectReason.DispatchDenied(_, desc)) ->
                  Expect.equal desc "Navigate(/admin)" "query string and fragment are scrubbed from DispatchDenied"
              | other -> failtestf "expected DispatchDenied with scrubbed route, got %A" other
          } ]
