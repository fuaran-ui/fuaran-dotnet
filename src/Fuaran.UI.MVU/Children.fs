namespace Fuaran.UI.MVU

// ============================================================================
//  Phase 3176 — a child's tree is placed in its host's tree under its own scope.
//
//  A host whose children are loaded on demand (`Fuaran.MVU`'s `Composition` and
//  `Linking`) places each live child's tree in its own through the renderer's
//  existing `NodeKind.Mount`: no new node kind, and `IFuaranRuntime` is not
//  widened. Three pieces meet at the mount:
//
//   - the PLACEMENT (`Children.place` / `Children.placeLinked`), which the host's
//     view calls: it records the child's current view under the child's scope
//     and returns the `Mount` node whose `OnBubble` wraps the child's boxed
//     message as the host's child case, pinned to the child's incarnation;
//   - the LOADER (`Children.runtime`), the runtime whose `TryLoadGuest` answers a
//     live child's scope with that child's current tree, and every other scope
//     and member as the runtime it wraps;
//   - the ADAPTER (`Children.install`), which installs the renderer's guest seam
//     and guest-sources hook, each composed over the one already installed: a
//     live child drawn under the loader is granted its host's runtime and an
//     ungated bubble, and the tree its placement recorded reads that child's
//     own binding sources; every other guest, under any scope, is decided by
//     the seam the host installed before it, or is unprivileged as it was with
//     none.
//
//  A child's scope id names its host, its id and its INCARNATION, so a child
//  dropped and initialised again draws from a fresh store and starts from its
//  seed. Nothing here compares boxed values: "the same child" is the same id and
//  the same incarnation (`Fuaran.MVU`'s `ChildValue`).
// ============================================================================

open System
open System.Collections.Generic
open Fuaran.MVU
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

/// The children of one host page. Its name is part of every scope id it forms, so two hosts in one page, each with
/// a child of the same id, hold separate stores. Create it once per host and keep it.
[<Sealed>]
type ChildHost(name: string) =
    do
        if String.IsNullOrWhiteSpace name then
            invalidArg "name" "a child host needs a non-empty name"

        if name.Contains ":" then
            invalidArg "name" (sprintf "a child host's name cannot contain ':' (%s)" name)

    // The incarnation of each child this host last placed live.
    let placed = Dictionary<string, int>()

    /// The host's name.
    member _.Name: string = name

    /// The scope id of incarnation `incarnation` of child `id`: `mvu-child:<host>:<id>#<incarnation>`. The host's
    /// name holds no ':' and the incarnation is the digits after the last '#', so two different (host, id,
    /// incarnation) triples never form the same scope id.
    member _.ScopeOf(id: string, incarnation: int) : string =
        sprintf "mvu-child:%s:%s#%d" name id incarnation

    member internal _.Placed = placed

/// The live children's views, by scope id: what the loader, the guest-sources hook and the seam read.
module internal LiveChildren =

    let private views = Dictionary<string, TreeView<obj>>()

    let tryView (scopeId: string) : TreeView<obj> option =
        match views.TryGetValue scopeId with
        | true, view -> Some view
        | _ -> None

    let isLive (scopeId: string) : bool = views.ContainsKey scopeId

    /// Record child `id`'s view at `incarnation`, or that it is not live (`None`). A scope the host placed before,
    /// at another incarnation or no longer live, is retired: its view forgotten and its state store disposed, so a
    /// later scope of the same id never inherits it.
    let place (host: ChildHost) (id: string) (incarnation: int) (view: TreeView<obj> option) : string =
        let scopeId = host.ScopeOf(id, incarnation)

        match host.Placed.TryGetValue id with
        | true, last when last <> incarnation || view.IsNone ->
            let retired = host.ScopeOf(id, last)
            views.Remove retired |> ignore
            StateStore.disposeScope retired
            host.Placed.Remove id |> ignore
        | _ -> ()

        match view with
        | Some v ->
            views[scopeId] <- v
            host.Placed[id] <- incarnation
        | None -> ()

        scopeId

/// The loader: every member is `inner`'s, except that a live child's scope loads that child's current tree.
[<Sealed>]
type internal ChildRuntime(inner: Runtime.IFuaranRuntime) =
    interface Runtime.IFuaranRuntime with
        member _.Call(endpoint, onResult) = inner.Call(endpoint, onResult)
        member _.Notify(channel, payload) = inner.Notify(channel, payload)
        member _.Navigate(route) = inner.Navigate(route)
        member _.SetState(key, value) = inner.SetState(key, value)
        member _.InvokeAiTool(toolName, args) = inner.InvokeAiTool(toolName, args)
        member _.WriteToClipboard(text) = inner.WriteToClipboard(text)

        member _.ReadFileBody(file, encoding, onRead) =
            inner.ReadFileBody(file, encoding, onRead)

        member _.Warn(message) = inner.Warn(message)
        member _.LayoutObserver = inner.LayoutObserver

        member _.TryRenderCustom(moduleId, componentId, props) =
            inner.TryRenderCustom(moduleId, componentId, props)

        member _.TryGetCustomRenderer(moduleId, componentId) =
            inner.TryGetCustomRenderer(moduleId, componentId)

        member _.TryRenderCustomInScope(scope, moduleId, componentId, props) =
            inner.TryRenderCustomInScope(scope, moduleId, componentId, props)

        member _.TryGetCustomRendererInScope(scope, moduleId, componentId) =
            inner.TryGetCustomRendererInScope(scope, moduleId, componentId)

        member _.CanDispatch(action) = inner.CanDispatch(action)

        member _.TryLoadGuest(scopeId) =
            match LiveChildren.tryView scopeId with
            | Some view -> Some view.Tree
            | None -> inner.TryLoadGuest scopeId

/// Placing a host's children in its tree.
[<RequireQualifiedAccess>]
module Children =

    /// The runtime a host draws under when its view places children: `inner` in every member, except that
    /// `TryLoadGuest` answers a live child's scope with the child's current tree, and every other scope as `inner`
    /// does. Make it once, from the runtime the host would otherwise draw under, and supply it through the mount's
    /// `configure` (`fun ctx -> { ctx with Runtime = runtime }`). Draw under this runtime itself: a runtime that
    /// wraps it is not the loader, and the adapter grants the children it draws nothing.
    let runtime (inner: Runtime.IFuaranRuntime) : Runtime.IFuaranRuntime = ChildRuntime(inner)

    /// The guest seam that composes over `previous`. A guest is FIRST-PARTY when its scope is a live child's AND
    /// the runtime it is drawn under is the loader itself (`runtime`): the renderer loaded its tree from that runtime
    /// for that scope, so the tree drawn is the one the placement recorded. A first-party child is granted its
    /// host's runtime, and its bubble is not passed to `previous`'s gate. Every other guest, including one drawn
    /// under a live child's scope by any other runtime, is decided by `previous`, and with none it is unprivileged,
    /// as the renderer leaves it. No mount naming a live child's scope is granted a two-way channel.
    let private seamOver (previous: Render.GuestSeam option) : Render.GuestSeam =
        let firstParty (ctx: Render.GuestSeamContext) (host: Runtime.IFuaranRuntime) =
            LiveChildren.isLive ctx.ScopeId
            && (match host with
                | :? ChildRuntime -> true
                | _ -> false)

        // `GateBubble` sees no runtime, so it takes `WrapRuntime`'s verdict for the same mount: the renderer asks
        // `WrapRuntime` first and hands both calls one context value, and the verdict is keyed by that value's
        // identity and used once. A `GateBubble` call that does not pair with the `WrapRuntime` just before it
        // finds no verdict and is not first-party, so a change in the renderer's calls fails closed.
        let verdict: (Render.GuestSeamContext * bool) option ref = ref None

        { WrapRuntime =
            fun ctx host ->
                let granted = firstParty ctx host
                verdict.Value <- Some(ctx, granted)

                if granted then
                    host
                else
                    match previous with
                    | Some seam -> seam.WrapRuntime ctx host
                    | None -> Runtime.UnprivilegedGuestRuntime(host, ctx.ScopeId) :> Runtime.IFuaranRuntime
          GateBubble =
            fun ctx rawBubble ->
                let granted =
                    match verdict.Value with
                    | Some(decided, granted) when obj.ReferenceEquals(decided, ctx) -> granted
                    | _ -> false

                verdict.Value <- None

                if granted then
                    rawBubble
                else
                    match previous with
                    | Some seam -> seam.GateBubble ctx rawBubble
                    | None -> rawBubble
          // A child of the loop is redrawn from its model, so it never needs the host to push into it; and a mount
          // naming a live child's scope is refused two-way whatever runtime draws it.
          GrantTwoWay =
            fun ctx ->
                if LiveChildren.isLive ctx.ScopeId then
                    false
                else
                    match previous with
                    | Some seam -> seam.GrantTwoWay ctx
                    | None -> false }

    /// The guest-sources hook that composes over `previous`: a live child's own sources when the tree drawn under
    /// its scope IS the tree its placement recorded (by reference), else `previous`'s answer.
    let private sourcesOver
        (previous: (string -> Node<obj> -> BindingResolver.BindingSources option) option)
        : string -> Node<obj> -> BindingResolver.BindingSources option =
        fun scopeId tree ->
            match LiveChildren.tryView scopeId with
            | Some view when obj.ReferenceEquals(view.Tree, tree) -> Some view.Sources
            | _ -> previous |> Option.bind (fun sourcesOf -> sourcesOf scopeId tree)

    let mutable private installedSeam: Render.GuestSeam option = None

    let mutable private installedSources: (string -> Node<obj> -> BindingResolver.BindingSources option) option =
        None

    let private isInstalled (current: 'a option) (mine: 'a option) : bool =
        match current, mine with
        | Some c, Some m -> obj.ReferenceEquals(c, m)
        | _ -> false

    /// Install the adapter: the renderer's guest seam and guest-sources hook, each composed over the one already
    /// installed, if any, which goes on deciding every scope that is not a live child's. Installing it again while
    /// it is still the installed one changes nothing, so it never wraps itself. Install a host's own guest seam
    /// BEFORE this: a seam installed after it replaces it.
    let install () : unit =
        let currentSeam = Render.currentGuestSeam ()

        if not (isInstalled currentSeam installedSeam) then
            let seam = seamOver currentSeam
            Render.installGuestSeam seam
            installedSeam <- Some seam

        let currentSources = Render.currentGuestSources ()

        if not (isInstalled currentSources installedSources) then
            let sourcesOf = sourcesOver currentSources
            Render.installGuestSources sourcesOf
            installedSources <- Some sourcesOf

    /// The `Mount` node that places incarnation `incarnation` of child `id`, whose current view is `view` (`None`
    /// when the child is not live). The child's tree is drawn under the scope `host.ScopeOf(id, incarnation)`, and
    /// each message it dispatches reaches the host as `cases.Msg` of a `ChildValue` carrying the child's id, that
    /// incarnation and the message. A child that is not live draws the mount's empty state. The node's id is
    /// `child:<id>`.
    let placeView
        (host: ChildHost)
        (cases: ChildCases<'msg, 'effect, 'resource>)
        (id: string)
        (incarnation: int)
        (view: TreeView<obj> option)
        : Node<'msg> =
        let scopeId = LiveChildren.place host id incarnation view

        let bubble (message: obj) : Action<'msg> =
            Action.dispatch (cases.Msg(Composition.toIncarnation id incarnation message))

        let spec: MountSpec<'msg> =
            { ScopeId = scopeId
              Inputs = None
              Channel = Fuaran.guestOutChannel
              OnBubble = Some bubble
              Capabilities = [] }

        Fuaran.mount ("child:" + id) spec

    /// Place child `id` of `comp` as `model` holds it (`placeView` at the child's current incarnation and view).
    let place
        (host: ChildHost)
        (comp: Composition<'flags, 'model, 'msg, 'effect, 'resource, TreeView<obj>>)
        (id: string)
        (model: 'model)
        : Node<'msg> =
        placeView host comp.Config.Cases id (Composition.incarnation comp id model) (Composition.view comp id model)

    /// Place child `id` of `linking`, whose body may be loaded on demand, as `model` holds it. A child whose body is
    /// not linked yet is not live, and draws the mount's empty state.
    let placeLinked
        (host: ChildHost)
        (linking: Linking<'flags, 'model, 'msg, 'effect, 'resource, TreeView<obj>>)
        (id: string)
        (model: 'model)
        : Node<'msg> =
        placeView
            host
            linking.Composition.Config.Cases
            id
            (Composition.incarnation linking.Composition id model)
            (Linking.view linking id model)
