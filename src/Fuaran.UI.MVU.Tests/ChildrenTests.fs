module Fuaran.UI.MVU.Tests.ChildrenTests

// ============================================================================
//  Phase 3176 — placing a host's children, on .NET.
//
//  What a placement, the loader and the adapter decide, read without a browser:
//  the scope id a child is drawn under, the `Mount` node a host's view gets, the
//  message its bubble hands the host, what the loader answers for each scope, and
//  how the adapter composes over a seam and a sources hook the host installed
//  first. The drawing itself (a child's tree on a mounted page, its controls'
//  values, its navigation running) is in the client render suite
//  (tests/fable-render/ChildTreeTests.fs), because the renderer draws under Fable.
//
//  Every case that installs anything clears the renderer's two hooks and every
//  scope in `finally`, so nothing reaches a later case.
// ============================================================================

open Expecto
open Fuaran.MVU
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.MVU

/// A test payload boxed for an obj-typed slot, which is never null.
let private nn (value: 'T) : obj = box value |> Unchecked.nonNull

type private ChildMsg = | Ping

type private HostMsg =
    | FromChild of ChildValue
    | Load of ChildLoad

type private HostEffect =
    | HostEffect of ChildValue
    | LoadChild of string

type private HostResource = HostResource of ChildValue

let private cases: ChildCases<HostMsg, HostEffect, HostResource> =
    { Msg = FromChild
      TryMsg =
        function
        | FromChild v -> Some v
        | Load _ -> None
      Effect = HostEffect
      TryEffect =
        function
        | HostEffect v -> Some v
        | LoadChild _ -> None
      Resource = HostResource
      TryResource = fun (HostResource v) -> Some v }

let private childTree (label: string) : Node<obj> =
    Fuaran.heading
        ("heading-" + label)
        { Defaults.heading with
            Text = TextSource.Literal label }

let private view (label: string) : TreeView<obj> =
    TreeView.create
        { BindingResolver.empty with
            QueryResults = Map.ofList [ "label", nn label ] }
        (childTree label)

let private mountSpecOf (node: Node<'msg>) : MountSpec<'msg> =
    match node.Kind with
    | NodeKind.Mount spec -> spec
    | other -> failtestf "expected a Mount node, got %A" other

/// A host runtime that records what it is asked to load and warns into a list.
type private Inner() =
    let warnings = ResizeArray<string>()
    member _.Warnings = List.ofSeq warnings

    interface Runtime.IFuaranRuntime with
        member _.Call(_, _) = ()
        member _.Notify(_, _) = ()
        member _.Navigate(_) = ()
        member _.SetState(_, _) = ()
        member _.InvokeAiTool(_, _) = ()
        member _.WriteToClipboard(_) = ()
        member _.ReadFileBody(_, _, _) = ()
        member _.Warn(message) = warnings.Add message
        member _.LayoutObserver = None
        member _.TryRenderCustom(_, _, _) = None
        member _.TryGetCustomRenderer(_, _) = None
        member _.TryRenderCustomInScope(_, _, _, _) = None
        member _.TryGetCustomRendererInScope(_, _, _) = None
        member _.CanDispatch(_) = true

        member _.TryLoadGuest(scopeId) =
            if scopeId = "host-own" then
                Some(childTree "the host's own guest")
            else
                None

let private seamContext (scopeId: string) : Render.GuestSeamContext =
    { ScopeId = scopeId
      Capabilities = []
      Channel = Fuaran.guestOutChannel
      DeclaredDirection = Fuaran.guestOutChannel.Direction }

// `Action.Dispatch` is the in-process message case, obsolete only as a reminder that it has no wire projection;
// reading what a bubble dispatches is what these cases are about.
#nowarn "44"

let private cleared (body: unit -> unit) =
    try
        body ()
    finally
        Render.clearGuestSeam ()
        Render.clearGuestSources ()
        StateStore.resetAllScopes ()

// The adapter, the renderer's hooks and the store's scopes are process-wide, so these cases run one at a time.
[<Tests>]
let tests =
    testSequenced
    <| testList
        "Children (Phase 3176)"
        [ testCase "a scope id names the host, the child and the incarnation"
          <| fun () ->
              let host = ChildHost("page")
              Expect.equal (host.ScopeOf("a", 1)) "mvu-child:page:a#1" "the form of a scope id"
              Expect.notEqual (host.ScopeOf("a", 1)) (host.ScopeOf("a", 2)) "a new incarnation is a new scope"
              Expect.notEqual (host.ScopeOf("a", 1)) (ChildHost("other").ScopeOf("a", 1)) "another host's child is too"
              // A child id may hold ':' and '#'; the host's name holds no ':' and the incarnation is the last '#'.
              Expect.notEqual (host.ScopeOf("a#1", 2)) (host.ScopeOf("a", 12)) "the incarnation never runs into the id"

          testCase "a host's name is non-empty and holds no ':'"
          <| fun () ->
              Expect.throws (fun () -> ChildHost("") |> ignore) "an empty name is refused"
              Expect.throws (fun () -> ChildHost("a:b") |> ignore) "a name holding ':' is refused"

          testCase "a placement is the mount of the child's scope, out-only, declaring no capability"
          <| fun () ->
              cleared (fun () ->
                  let host = ChildHost("placement")
                  let node = Children.placeView host cases "a" 3 (Some(view "A"))
                  let spec = mountSpecOf node
                  Expect.equal node.Id "child:a" "the node's id names the child"
                  Expect.equal spec.ScopeId (host.ScopeOf("a", 3)) "the mount's scope is the child's"
                  Expect.equal spec.Channel Fuaran.guestOutChannel "its channel is out-only"
                  Expect.isEmpty spec.Capabilities "and it requests no capability"
                  Expect.isNone spec.Inputs "and passes no inputs")

          testCase "a child's bubbled message reaches the host as that child's, at that incarnation"
          <| fun () ->
              cleared (fun () ->
                  let host = ChildHost("bubble")
                  let spec = mountSpecOf (Children.placeView host cases "a" 2 (Some(view "A")))

                  match spec.OnBubble |> Option.map (fun bubble -> bubble (nn Ping)) with
                  | Some(Action.Dispatch(FromChild value)) ->
                      Expect.equal value.Id "a" "the child's id"
                      Expect.equal value.Incarnation 2 "the child's incarnation"
                      Expect.equal (unbox<ChildMsg> value.Value) Ping "and the message"
                  | other -> failtestf "expected the host's child case, got %A" other)

          testCase "the loader answers a live child's scope with its tree, and every other scope as its inner runtime"
          <| fun () ->
              cleared (fun () ->
                  let host = ChildHost("loader")
                  let runtime = Children.runtime (Inner())
                  Children.placeView host cases "a" 1 (Some(view "A")) |> ignore
                  Children.placeView host cases "b" 1 None |> ignore

                  Expect.equal
                      (runtime.TryLoadGuest(host.ScopeOf("a", 1)) |> Option.map _.Id)
                      (Some "heading-A")
                      "a live child's tree"

                  Expect.isNone (runtime.TryLoadGuest(host.ScopeOf("b", 1))) "a child that is not live has none"

                  Expect.equal
                      (runtime.TryLoadGuest "host-own" |> Option.map _.Id)
                      (Some "heading-the host's own guest")
                      "and a scope of the host's own is its inner runtime's")

          testCase "a child placed at a new incarnation retires the old scope and its store"
          <| fun () ->
              cleared (fun () ->
                  let host = ChildHost("retire")
                  let runtime = Children.runtime (Inner())
                  let first = host.ScopeOf("a", 1)
                  Children.placeView host cases "a" 1 (Some(view "first")) |> ignore
                  (StateStore.forScope first).Set("draft", nn "first life")

                  Children.placeView host cases "a" 2 (Some(view "second")) |> ignore

                  Expect.isNone (runtime.TryLoadGuest first) "the first incarnation's scope is no longer live"
                  Expect.isNone ((StateStore.forScope first).Get "draft") "and its store was disposed"

                  Expect.equal
                      (runtime.TryLoadGuest(host.ScopeOf("a", 2)) |> Option.map _.Id)
                      (Some "heading-second")
                      "the second is live"

                  Children.placeView host cases "a" 2 None |> ignore
                  Expect.isNone (runtime.TryLoadGuest(host.ScopeOf("a", 2))) "and a dropped child is no longer live")

          testCase "the adapter answers a child's sources for the tree its placement recorded, and for no other"
          <| fun () ->
              cleared (fun () ->
                  let host = ChildHost("sources")

                  let hostOwn =
                      { BindingResolver.empty with
                          Filters = Map.ofList [ "f", "x" ] }

                  Render.installGuestSources (fun scope _ -> if scope = "host-own" then Some hostOwn else None)
                  Children.install ()
                  let recorded = view "A"
                  Children.placeView host cases "a" 1 (Some recorded) |> ignore
                  let sourcesOf = (Render.currentGuestSources ()).Value
                  let scope = host.ScopeOf("a", 1)

                  Expect.equal
                      (sourcesOf scope recorded.Tree |> Option.map _.QueryResults)
                      (Some(Map.ofList [ "label", nn "A" ]))
                      "the recorded tree reads the child's own sources"

                  // The same tree built again: the same node, the same text, and not the recorded value.
                  let lookalike = childTree "A"
                  Expect.equal lookalike.Id recorded.Tree.Id "the look-alike has the recorded tree's id"
                  Expect.isFalse (obj.ReferenceEquals(lookalike, recorded.Tree)) "and is another value"
                  Expect.isNone (sourcesOf scope lookalike) "but another tree under the child's scope reads none"

                  Expect.equal
                      (sourcesOf "host-own" lookalike |> Option.map _.Filters)
                      (Some hostOwn.Filters)
                      "the earlier hook answers for its own scope"

                  Expect.isNone (sourcesOf "unknown" lookalike) "and nothing answers for a scope neither knows")

          testCase "the adapter grants a first-party child its host's runtime, and no other guest"
          <| fun () ->
              cleared (fun () ->
                  let host = ChildHost("seam")
                  let inner = Inner()
                  let loader = Children.runtime inner
                  Children.install ()
                  Children.placeView host cases "a" 1 (Some(view "A")) |> ignore
                  let seam = (Render.currentGuestSeam ()).Value
                  let child = seamContext (host.ScopeOf("a", 1))

                  Expect.isTrue
                      (obj.ReferenceEquals(seam.WrapRuntime child loader, loader))
                      "the child is granted the host's runtime"

                  let notLoader = seam.WrapRuntime child inner

                  Expect.isFalse
                      (obj.ReferenceEquals(notLoader, inner))
                      "but not when it is drawn under another runtime"

                  Expect.isFalse
                      (notLoader.CanDispatch(Runtime.ActionDescriptor.Navigate "/x"))
                      "where it is unprivileged, as with no seam"

                  let stranger = seam.WrapRuntime (seamContext "unknown") loader

                  Expect.isFalse
                      (obj.ReferenceEquals(stranger, loader))
                      "a guest of an unknown scope is not granted it"

                  Expect.isFalse
                      (stranger.CanDispatch(Runtime.ActionDescriptor.Navigate "/x"))
                      "it is unprivileged, as with no seam"

                  Expect.isFalse (seam.GrantTwoWay child) "and no child is granted a two-way channel")

          testCase "the adapter consults the seam the host installed first for every guest that is not first-party"
          <| fun () ->
              cleared (fun () ->
                  let host = ChildHost("composed")
                  let asked = ResizeArray<string>()

                  let hostSeam: Render.GuestSeam =
                      { WrapRuntime =
                          fun ctx runtime ->
                              asked.Add ctx.ScopeId
                              runtime
                        GateBubble = fun _ raw -> raw
                        GrantTwoWay = fun ctx -> ctx.ScopeId = "host-own" }

                  Render.installGuestSeam hostSeam
                  Children.install ()
                  Children.placeView host cases "a" 1 (Some(view "A")) |> ignore
                  let seam = (Render.currentGuestSeam ()).Value
                  let inner = Inner()
                  let loader = Children.runtime inner
                  let childScope = host.ScopeOf("a", 1)

                  seam.WrapRuntime (seamContext "host-own") loader |> ignore
                  seam.WrapRuntime (seamContext childScope) loader |> ignore
                  seam.WrapRuntime (seamContext childScope) inner |> ignore

                  Expect.equal
                      (List.ofSeq asked)
                      [ "host-own"; childScope ]
                      "the host's seam decides its own scope, and a child's scope drawn by a runtime not the loader"

                  Expect.isTrue (seam.GrantTwoWay(seamContext "host-own")) "including the grants it makes"

                  Expect.isFalse
                      (seam.GrantTwoWay(seamContext childScope))
                      "but a mount naming a live child's scope is never two-way")

          testCase "a child's bubble passes the earlier gate only when the same mount's runtime was first-party"
          <| fun () ->
              cleared (fun () ->
                  let host = ChildHost("bubble-gate")
                  let gated = ResizeArray<string>()

                  let hostSeam: Render.GuestSeam =
                      { WrapRuntime = fun _ runtime -> runtime
                        GateBubble =
                          fun ctx _ ->
                              gated.Add ctx.ScopeId
                              ignore
                        GrantTwoWay = fun _ -> false }

                  Render.installGuestSeam hostSeam
                  Children.install ()
                  Children.placeView host cases "a" 1 (Some(view "A")) |> ignore
                  let seam = (Render.currentGuestSeam ()).Value
                  let inner = Inner()
                  let loader = Children.runtime inner
                  let raw: obj -> unit = ignore
                  let childScope = host.ScopeOf("a", 1)

                  // First-party: the runtime and the bubble of one mount, one context value, in the renderer's order.
                  let mount = seamContext childScope
                  seam.WrapRuntime mount loader |> ignore
                  Expect.isTrue (obj.ReferenceEquals(seam.GateBubble mount raw, raw)) "a first-party bubble is ungated"
                  Expect.isEmpty gated "and the earlier gate is not asked"

                  // The verdict is used once.
                  seam.GateBubble mount raw |> ignore
                  Expect.equal (List.ofSeq gated) [ childScope ] "a second bubble with no runtime before it is gated"

                  // Drawn by a runtime that is not the loader.
                  gated.Clear()
                  let other = seamContext childScope
                  seam.WrapRuntime other inner |> ignore
                  seam.GateBubble other raw |> ignore
                  Expect.equal (List.ofSeq gated) [ childScope ] "a non-loader guest's bubble goes to the earlier gate"

                  // A context that is equal but not the one the runtime was decided for does not pair.
                  gated.Clear()
                  seam.WrapRuntime (seamContext childScope) loader |> ignore
                  seam.GateBubble (seamContext childScope) raw |> ignore

                  Expect.equal
                      (List.ofSeq gated)
                      [ childScope ]
                      "an unpaired bubble is not first-party, so a changed call pattern fails closed")

          testCase "an unprivileged guest cannot load a live child through a nested mount"
          <| fun () ->
              cleared (fun () ->
                  let host = ChildHost("nested")
                  let loader = Children.runtime (Inner())
                  Children.placeView host cases "a" 1 (Some(view "A")) |> ignore

                  let unprivileged =
                      Runtime.UnprivilegedGuestRuntime(loader, "foreign") :> Runtime.IFuaranRuntime

                  Expect.isSome (loader.TryLoadGuest(host.ScopeOf("a", 1))) "the loader answers the child's scope"

                  Expect.isNone
                      (unprivileged.TryLoadGuest(host.ScopeOf("a", 1)))
                      "an unprivileged guest's runtime loads no guest, so its nested mount draws the empty state")

          testCase "installing the adapter twice does not stack it"
          <| fun () ->
              cleared (fun () ->
                  Children.install ()
                  let seam = Render.currentGuestSeam ()
                  let sources = Render.currentGuestSources ()
                  Children.install ()

                  Expect.isTrue
                      (obj.ReferenceEquals((Render.currentGuestSeam ()).Value, seam.Value))
                      "the seam is the one installed first"

                  Expect.isTrue
                      (obj.ReferenceEquals((Render.currentGuestSources ()).Value, sources.Value))
                      "and so is the sources hook")

          testCase "a child whose body is not linked yet is placed, and not live"
          <| fun () ->
              cleared (fun () ->
                  let host = ChildHost("linked")

                  let composition
                      : Composition<unit, ChildrenState * ChildLinks, HostMsg, HostEffect, HostResource, TreeView<obj>> =
                      Composition.create
                          { Cases = cases
                            Registrations = [ ChildRegistration.manifestOnly (ChildManifest.usingHost "lazy" []) ]
                            Get = fst
                            Set = fun children (_, links) -> children, links
                            Flags = fun _ _ -> ()
                            Admit = fun _ _ -> true
                            OnUninitialised = Refuse
                            OnInitFailed = fun _ _ -> [] }

                  let loadCases: LoadCases<HostMsg, HostEffect> =
                      { Msg = Load
                        TryMsg =
                          function
                          | Load load -> Some load
                          | FromChild _ -> None
                        Effect = LoadChild
                        TryEffect =
                          function
                          | LoadChild id -> Some id
                          | HostEffect _ -> None }

                  let linking =
                      Linking.create
                          loadCases
                          snd
                          (fun links (children, _) -> children, links)
                          (ChildTable())
                          composition

                  let node =
                      Children.placeLinked host linking "lazy" (ChildrenState.empty, ChildLinks.empty)

                  let runtime = Children.runtime (Inner())
                  Expect.equal (mountSpecOf node).ScopeId (host.ScopeOf("lazy", 0)) "it is placed at incarnation 0"
                  Expect.isNone (runtime.TryLoadGuest(host.ScopeOf("lazy", 0))) "and has no tree to draw") ]
