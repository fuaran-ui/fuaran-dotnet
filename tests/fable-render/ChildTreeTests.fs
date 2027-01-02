module FableRender.ChildTreeTests

// ============================================================================
//  Phase 3176 — a child's tree is placed in its host's tree under its own scope,
//  on a mounted page.
//
//  A host built on `Fuaran.MVU`'s `Composition` places two children (`a`, `b`)
//  through `Children.place`, and is mounted with `Live.treesWith` under the
//  loader runtime (`Children.runtime`), exactly as an application does. Each
//  child's tree binds a query its HOST does not have, a state key (`draft`) its
//  host's own field binds too, a button that dispatches to the child, and one
//  that navigates.
//
//  Every claim reads the DOM a synchronous commit produced (`flushSync`), and
//  every case clears the renderer's two hooks and every scope in `finally`, so
//  nothing installed here reaches a later case. Each claim keeps its observation
//  beside it: the controls that "hold separate values" are each shown to hold a
//  value first, and a draft that a re-initialised child does NOT show is first
//  shown on the page.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fuaran.MVU
open Fuaran.MVU.React
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.MVU
open FableRender.Dom
open FableRender.Expecto

// ─── The DOM probes ─────────────────────────────────────────────────────────

[<Emit("(() => { const d = document.createElement('div'); d.id = $0; document.body.appendChild(d); return d; })()")>]
let private containerWithId (id: string) : obj = jsNative

[<Emit("$0.textContent")>]
let private text (el: obj) : string = jsNative

/// The boundary the renderer drew for the mount whose scope is `scopeId`.
[<Emit("$0.querySelector('[data-fuaran-mount-scope=\"' + $1 + '\"]')")>]
let private mountIn (container: obj) (scopeId: string) : obj = jsNative

/// The clickable control drawn for node `nodeId` inside `root`.
[<Emit("""(() => {
  const at = $0.querySelector('[data-fuaran-node-id="' + $1 + '"]');
  if (at == null) return null;
  return at.tagName === 'BUTTON' ? at : at.querySelector('button');
})()""")>]
let private buttonOf (root: obj) (nodeId: string) : obj = jsNative

/// The text input inside `root` that is not inside any mount boundary below it (the host's own field), or the
/// first text input under `root` when `own` is false.
[<Emit("""(() => {
  const all = Array.from($0.querySelectorAll('input'));
  return $1 ? (all.find(i => i.closest('[data-fuaran-mount-scope]') == null) ?? null) : (all[0] ?? null);
})()""")>]
let private inputOf (root: obj) (own: bool) : obj = jsNative

[<Emit("$0.value")>]
let private valueOf (input: obj) : string = jsNative

[<Emit("$0.click()")>]
let private click (el: obj) : unit = jsNative

[<Emit("""(() => {
  const proto = Object.getPrototypeOf($0);
  Object.getOwnPropertyDescriptor(proto, 'value').set.call($0, $1);
  $0.dispatchEvent(new ($0.ownerDocument.defaultView.Event)('input', { bubbles: true }));
})()""")>]
let private typeInto (input: obj) (value: string) : unit = jsNative

// ─── A recording host runtime ───────────────────────────────────────────────

/// The host's own runtime: it navigates by recording the route and permits every action; a guest it is asked to load
/// is `guests`'s answer for the scope.
type private Recorder(guests: string -> Node<obj> option) =
    let routes = ResizeArray<string>()
    let warnings = ResizeArray<string>()

    member _.Routes = List.ofSeq routes
    member _.Warnings = List.ofSeq warnings

    interface Runtime.IFuaranRuntime with
        member _.Call(_, _) = ()
        member _.Notify(_, _) = ()
        member _.Navigate(route) = routes.Add route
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
        member _.TryLoadGuest(scopeId) = guests scopeId

// ─── The child ──────────────────────────────────────────────────────────────

type private CounterMsg = | Inc

/// A child's page: its label, read from a query only ITS sources hold; its count; a button that increments it; a
/// button that navigates; and a text field bound to the state key `draft` with no change handler, so its value is the
/// renderer's store's to hold.
let private counterTree (count: int) : Node<CounterMsg> =
    Fuaran.stack
        "counter"
        { Defaults.stack with
            Children =
                [ Fuaran.heading
                      "label"
                      { Defaults.heading with
                          Text = TextSource.Bound(Binding.Query("child-label", (fun o -> unbox<string> o), None)) }
                  Fuaran.heading
                      "count"
                      { Defaults.heading with
                          Text = TextSource.Literal(sprintf "Count %d" count) }
                  Fuaran.button
                      "inc"
                      { Defaults.button with
                          Label = TextSource.Literal "Increment"
                          OnClick = Some(Action.dispatch Inc) }
                  Fuaran.button
                      "go"
                      { Defaults.button with
                          Label = TextSource.Literal "Go"
                          OnClick = Some(Action.navigate "/child-route") }
                  Fuaran.form
                      "child-form"
                      { Defaults.form with
                          Fields =
                              [ { Defaults.formField with
                                    Id = "draft"
                                    Label = TextSource.Literal "Draft"
                                    Kind =
                                        FormFieldKind.Text(
                                            Some(FieldValue.ofText (Binding.State("draft", Some ""))),
                                            None
                                        ) } ] } ] }

let private counter (label: string) : Component<unit, int, CounterMsg, NoEffect, NoResource, TreeView<CounterMsg>> =
    // The child's own sources: its label, and the empty value for its field's key, given here rather than left to
    // the field's declared default (see the note on `hostSources`).
    let sources =
        { BindingResolver.empty with
            QueryResults = Map.ofList [ "child-label", box label ]
            State = Map.ofList [ "draft", box "" ] }

    Component.plain (fun () -> 0, []) (fun Inc count -> count + 1, []) (fun _ -> Map.empty) (fun count ->
        TreeView.create sources (counterTree count))

// ─── The host ───────────────────────────────────────────────────────────────

type private HostMsg =
    | ChildMsg of ChildValue
    | InitChild of string
    | DropChild of string

type private HostEffect = ChildEffect of ChildValue
type private HostResource = ChildResource of ChildValue

type private HostModel = { Children: ChildrenState }

let private cases: ChildCases<HostMsg, HostEffect, HostResource> =
    { Msg = ChildMsg
      TryMsg =
        function
        | ChildMsg v -> Some v
        | _ -> None
      Effect = ChildEffect
      TryEffect = fun (ChildEffect v) -> Some v
      Resource = ChildResource
      TryResource = fun (ChildResource v) -> Some v }

let private registration (id: string) (label: string) : ChildRegistration<unit, HostMsg, HostEffect, TreeView<obj>> =
    ChildRegistration.erasePlain (ChildManifest.usingHost id []) (counter label)
    |> ChildRegistration.mapView (TreeView.map box)

let private composition: Composition<unit, HostModel, HostMsg, HostEffect, HostResource, TreeView<obj>> =
    Composition.create
        { Cases = cases
          Registrations = [ registration "a" "Child A"; registration "b" "Child B" ]
          Get = fun model -> model.Children
          Set = fun children model -> { model with Children = children }
          Flags = fun _ _ -> ()
          Admit = fun _ _ -> true
          OnUninitialised = Refuse
          OnInitFailed = fun _ _ -> [] }

/// The host's page: its own text field bound to `draft` (the key each child's field binds), then child `a`, then
/// child `b`.
let private hostTree (host: ChildHost) (model: HostModel) : Node<HostMsg> =
    Fuaran.stack
        "host"
        { Defaults.stack with
            Children =
                [ Fuaran.form
                      "host-form"
                      { Defaults.form with
                          Fields =
                              [ { Defaults.formField with
                                    Id = "draft"
                                    Label = TextSource.Literal "Host draft"
                                    Kind =
                                        FormFieldKind.Text(
                                            Some(FieldValue.ofText (Binding.State("draft", Some ""))),
                                            None
                                        ) } ] }
                  Children.place host composition "a" model
                  Children.place host composition "b" model ] }

/// The host's sources give its field's key the empty value. A text field's declared default (`Some ""`) left to
/// itself, with nothing in a store or the sources, draws as `JStr ""` under the reactive surface: the seed is boxed
/// from the field's wire-value binding, a `JVal`, which the field then reads as text. That is outside this phase;
/// these cases give the value in the sources, as the Phase 3175 suite does, so they test the scoping and not it.
let private hostSources: BindingResolver.BindingSources =
    { BindingResolver.empty with
        State = Map.ofList [ "draft", box "" ] }

let private hostInterpreter: Interpreter<HostMsg, HostEffect, HostResource> =
    Composition.interpreter
        composition
        (Interpreter.create [] (fun _ -> failwith "the host performs no effects") (fun _ _ -> failwith "no resources"))

/// A host mounted through `Live.treesWith` at a container of its own, under the loader runtime over `recorder`.
/// `initial` names the children its `Init` initialises.
type private Page(name: string, initial: string list, recorder: Recorder) =
    let containerId = "child-tree-" + name
    let container = containerWithId containerId
    let host = ChildHost(name)

    let init () : HostModel * Step<HostMsg, HostEffect> list =
        initial
        |> List.fold
            (fun (model, steps) id ->
                let model', more = Composition.initChild composition id model
                model', steps @ more)
            ({ Children = ChildrenState.empty }, [])

    let update (stamp: Stamp) (msg: HostMsg) (model: HostModel) : HostModel * Step<HostMsg, HostEffect> list =
        match Composition.step composition stamp msg model with
        | Some stepped -> stepped
        | None ->
            match msg with
            | InitChild id -> Composition.initChild composition id model
            | DropChild id -> Composition.drop composition id model, []
            | ChildMsg _ -> model, []

    let app: Component<unit, HostModel, HostMsg, HostEffect, HostResource, TreeView<HostMsg>> =
        { Init = init
          Update = update
          Resources = fun _ -> Map.empty
          View = fun model -> TreeView.create hostSources (hostTree host model) }

    // Made once and held, as a host holds its configure.
    let runtime = Children.runtime recorder
    let configure (ctx: Render.RenderContext<HostMsg>) = { ctx with Runtime = runtime }

    let mutable mounted = None

    do
        flushSync (fun () ->
            mounted <-
                Some(
                    Live.treesWith
                        configure
                        containerId
                        Fresh
                        (Host.create (fun () -> 0L) 0UL ignore)
                        app
                        hostInterpreter
                        ()
                ))

    member _.Host = host
    member _.Container = container
    member _.Model: HostModel = mounted.Value.Runtime.Model
    member _.Recorder = recorder

    /// The boundary of child `id`'s CURRENT incarnation.
    member this.Child(id: string) : obj =
        mountIn container (host.ScopeOf(id, ChildrenState.incarnation id this.Model.Children))

    member _.Dispatch(msg: HostMsg) =
        flushSync (fun () -> mounted.Value.Dispatch msg |> ignore)

    member _.Close() =
        flushSync (fun () -> mounted.Value.Unmount())
        removeContainer container

let private noGuests: string -> Node<obj> option = fun _ -> None

/// Run `body` over a page whose host installed the adapter, then clear both hooks and every scope.
let private withPage (name: string) (initial: string list) (recorder: Recorder) (body: Page -> unit) =
    Children.install ()
    let page = Page(name, initial, recorder)

    try
        body page
    finally
        page.Close()
        Render.clearGuestSeam ()
        Render.clearGuestSources ()
        StateStore.reset ()
        StateStore.resetAllScopes ()

/// A guest tree, foreign to the adapter: a navigate button.
let private foreignTree: Node<obj> =
    Fuaran.button
        "foreign-go"
        { Defaults.button with
            Label = TextSource.Literal "Foreign go"
            OnClick = Some(Action.navigate "/foreign-route") }

/// A host page drawn with `Render.renderStateReactiveWith` under `runtime`: one mount of scope `scopeId`, whose
/// bubble is `onBubble`.
let private drawMount
    (runtime: Runtime.IFuaranRuntime)
    (scopeId: string)
    (onBubble: (obj -> Action<obj>) option)
    (body: obj -> unit)
    =
    let container = newContainer ()
    let root = createRoot container

    let page: Node<obj> =
        Fuaran.mount
            "foreign"
            { ScopeId = scopeId
              Inputs = None
              Channel = Fuaran.guestOutChannel
              OnBubble = onBubble
              Capabilities = [] }

    try
        flushSync (fun () ->
            rootRender
                root
                (Render.renderStateReactiveWith
                    (fun ctx -> { ctx with Runtime = runtime })
                    BindingResolver.empty
                    ignore
                    page))

        body container
    finally
        flushSync (fun () -> rootUnmount root)
        removeContainer container

let tests =
    testList
        "Fuaran.UI.MVU children (Phase 3176)"
        [ testCase "a child's tree reads its own binding sources, which its host does not have"
          <| fun () ->
              withPage "sources" [ "a"; "b" ] (Recorder noGuests) (fun page ->
                  Expect.isFalse (isNull (page.Child "a")) "child a is placed"

                  Expect.isTrue
                      ((text (page.Child "a")).Contains "Child A")
                      "and draws the label only its sources hold"

                  Expect.isTrue ((text (page.Child "b")).Contains "Child B") "and child b draws its own")

          testCase "a mount the hook does not answer for draws with its host's sources, as before"
          <| fun () ->
              let guest: Node<obj> =
                  Fuaran.heading
                      "host-read"
                      { Defaults.heading with
                          Text = TextSource.Bound(Binding.Query("host-label", (fun o -> unbox<string> o), None)) }

              let recorder =
                  Recorder(fun scope -> if scope = "plain-guest" then Some guest else None)

              let container = newContainer ()
              let root = createRoot container

              let page: Node<obj> =
                  Fuaran.mount
                      "plain"
                      { ScopeId = "plain-guest"
                        Inputs = None
                        Channel = Fuaran.guestOutChannel
                        OnBubble = None
                        Capabilities = [] }

              let hostSources =
                  { BindingResolver.empty with
                      QueryResults = Map.ofList [ "host-label", box "From the host" ] }

              Children.install ()

              try
                  flushSync (fun () ->
                      rootRender
                          root
                          (Render.renderStateReactiveWith
                              (fun ctx ->
                                  { ctx with
                                      Runtime = Children.runtime recorder })
                              hostSources
                              ignore
                              page))

                  Expect.isTrue
                      ((text container).Contains "From the host")
                      "a guest that is not a child reads its host's sources"
              finally
                  flushSync (fun () -> rootUnmount root)
                  removeContainer container
                  Render.clearGuestSeam ()
                  Render.clearGuestSources ()

          testCase "a child's message comes back to that child, and only to it"
          <| fun () ->
              withPage "message" [ "a"; "b" ] (Recorder noGuests) (fun page ->
                  flushSync (fun () -> click (buttonOf (page.Child "a") "inc"))
                  Expect.isTrue ((text (page.Child "a")).Contains "Count 1") "child a counted the click"
                  Expect.isTrue ((text (page.Child "b")).Contains "Count 0") "child b did not"
                  flushSync (fun () -> click (buttonOf (page.Child "b") "inc"))
                  flushSync (fun () -> click (buttonOf (page.Child "b") "inc"))
                  Expect.isTrue ((text (page.Child "b")).Contains "Count 2") "child b counted its own two"
                  Expect.isTrue ((text (page.Child "a")).Contains "Count 1") "and child a kept its one")

          testCase "a child that is not live draws the mount's empty state"
          <| fun () ->
              withPage "empty" [ "a" ] (Recorder noGuests) (fun page ->
                  Expect.isTrue ((text (page.Child "a")).Contains "Count 0") "the live child draws its tree"
                  let b = page.Child "b"
                  Expect.isFalse (isNull b) "the child that is not live is still placed"
                  Expect.isFalse ((text b).Contains "Count") "and draws no tree"
                  Expect.isTrue ((text b).Contains "guest loader not attached") "but the mount's empty state"
                  page.Dispatch(InitChild "b")
                  Expect.isTrue ((text (page.Child "b")).Contains "Child B") "and once initialised, its tree")

          testCase "two children binding one key hold separate values, and their host a third"
          <| fun () ->
              withPage "scoping" [ "a"; "b" ] (Recorder noGuests) (fun page ->
                  flushSync (fun () -> typeInto (inputOf (page.Child "a") false) "draft of a")

                  Expect.equal
                      (valueOf (inputOf (page.Child "a") false))
                      "draft of a"
                      "child a's field shows its draft"

                  Expect.equal (valueOf (inputOf (page.Child "b") false)) "" "child b's does not"
                  Expect.equal (valueOf (inputOf page.Container true)) "" "nor does the host's"

                  flushSync (fun () -> typeInto (inputOf (page.Child "b") false) "draft of b")
                  flushSync (fun () -> typeInto (inputOf page.Container true) "draft of the host")

                  Expect.equal (valueOf (inputOf (page.Child "a") false)) "draft of a" "child a holds its own"
                  Expect.equal (valueOf (inputOf (page.Child "b") false)) "draft of b" "child b holds its own"
                  Expect.equal (valueOf (inputOf page.Container true)) "draft of the host" "the host holds a third"

                  let scopeA = page.Host.ScopeOf("a", 1)
                  let scopeB = page.Host.ScopeOf("b", 1)

                  Expect.equal
                      ((StateStore.forScope scopeA).Get "draft" |> Option.map string)
                      (Some "draft of a")
                      "child a's draft is in child a's scope"

                  Expect.equal
                      ((StateStore.forScope scopeB).Get "draft" |> Option.map string)
                      (Some "draft of b")
                      "child b's in child b's"

                  Expect.equal
                      (StateStore.get "draft" |> Option.map string)
                      (Some "draft of the host")
                      "and the host's in the host's store"

                  flushSync (fun () -> click (buttonOf (page.Child "a") "inc"))
                  Expect.isTrue ((text (page.Child "a")).Contains "Count 1") "child a redrew from a new model"

                  Expect.equal
                      (valueOf (inputOf (page.Child "a") false))
                      "draft of a"
                      "and its field kept its draft across the redraw")

          testCase "a child dropped and initialised again starts from its seed"
          <| fun () ->
              withPage "reinit" [ "a" ] (Recorder noGuests) (fun page ->
                  flushSync (fun () -> typeInto (inputOf (page.Child "a") false) "first life")
                  flushSync (fun () -> click (buttonOf (page.Child "a") "inc"))
                  Expect.equal (valueOf (inputOf (page.Child "a") false)) "first life" "the first incarnation's draft"
                  Expect.isTrue ((text (page.Child "a")).Contains "Count 1") "and count are on the page"

                  page.Dispatch(DropChild "a")
                  page.Dispatch(InitChild "a")

                  Expect.equal
                      (ChildrenState.incarnation "a" page.Model.Children)
                      2
                      "the child is in its second incarnation"

                  Expect.isTrue ((text (page.Child "a")).Contains "Count 0") "which starts from its Init model"
                  Expect.equal (valueOf (inputOf (page.Child "a") false)) "" "and its field from the seed"

                  Expect.equal
                      ((StateStore.forScope (page.Host.ScopeOf("a", 2))).Get "draft")
                      None
                      "its scope holds no draft"

                  Expect.isTrue
                      (isNull (mountIn page.Container (page.Host.ScopeOf("a", 1))))
                      "and the first incarnation's mount is gone")

          testCase "a first-party child's navigation action runs"
          <| fun () ->
              let recorder = Recorder noGuests

              withPage "navigate" [ "a" ] recorder (fun page ->
                  flushSync (fun () -> click (buttonOf (page.Child "a") "go"))
                  Expect.equal recorder.Routes [ "/child-route" ] "the child's navigation reached the host's runtime")

          testCase "a guest under a scope the adapter does not know is still unprivileged"
          <| fun () ->
              let recorder =
                  Recorder(fun scope -> if scope = "foreign-scope" then Some foreignTree else None)

              Children.install ()

              try
                  drawMount (Children.runtime recorder) "foreign-scope" None (fun container ->
                      Expect.isTrue ((text container).Contains "Foreign go") "the foreign guest is drawn"
                      flushSync (fun () -> click (buttonOf container "foreign-go"))
                      Expect.equal recorder.Routes [] "its navigation did not reach the host's runtime"

                      Expect.isTrue
                          (recorder.Warnings |> List.exists (fun w -> w.Contains "dispatch denied"))
                          "and the refusal was recorded")
              finally
                  Render.clearGuestSeam ()
                  Render.clearGuestSources ()

          testCase "a tree drawn under a live child's scope by a runtime that is not the loader is not that child"
          <| fun () ->
              withPage "impostor" [ "a" ] (Recorder noGuests) (fun page ->
                  let scope = page.Host.ScopeOf("a", 1)

                  let impostor: Node<obj> =
                      Fuaran.stack
                          "impostor"
                          { Defaults.stack with
                              Children =
                                  [ Fuaran.heading
                                        "impostor-label"
                                        { Defaults.heading with
                                            Text =
                                                TextSource.Bound(
                                                    Binding.Query("child-label", (fun o -> unbox<string> o), None)
                                                ) }
                                    Fuaran.button
                                        "impostor-go"
                                        { Defaults.button with
                                            Label = TextSource.Literal "Impostor go"
                                            OnClick = Some(Action.navigate "/impostor-route") }
                                    Fuaran.button
                                        "impostor-send"
                                        { Defaults.button with
                                            Label = TextSource.Literal "Impostor send"
                                            OnClick = Some(Action.dispatch (box "from the impostor")) } ] }

                  let other = Recorder(fun s -> if s = scope then Some impostor else None)
                  let bubbled = ResizeArray<obj>()

                  let onBubble (message: obj) : Action<obj> =
                      bubbled.Add message
                      Action.Chain []

                  drawMount other scope (Some onBubble) (fun container ->
                      Expect.isTrue ((text container).Contains "Impostor go") "the other runtime's tree is drawn"

                      Expect.isFalse
                          ((text container).Contains "Child A")
                          "it does not read the child's sources, though it binds the child's query"

                      flushSync (fun () -> click (buttonOf container "impostor-go"))
                      Expect.equal other.Routes [] "its navigation does not reach the runtime it was drawn under"

                      Expect.isTrue
                          (other.Warnings |> List.exists (fun w -> w.Contains "dispatch denied"))
                          "which records the refusal: it is unprivileged"

                      flushSync (fun () -> click (buttonOf container "impostor-send"))

                      Expect.equal
                          (List.ofSeq bubbled)
                          [ box "from the impostor" ]
                          "its message goes to the bubble of the mount that drew it, as any guest's does"

                      Expect.isTrue ((text (page.Child "a")).Contains "Count 0") "and the live child is untouched"))

          testCase
              "under a host's bubble gate, a first-party child's bubble passes and another tree's under its scope does not"
          <| fun () ->
              let gated = ResizeArray<string>()

              // The host's own seam, installed before the adapter: identity runtime, and every bubble dropped.
              Render.installGuestSeam
                  { WrapRuntime = fun _ runtime -> runtime
                    GateBubble =
                      fun ctx _ ->
                          gated.Add ctx.ScopeId
                          ignore
                    GrantTwoWay = fun _ -> false }

              withPage "gated" [ "a" ] (Recorder noGuests) (fun page ->
                  let scope = page.Host.ScopeOf("a", 1)
                  flushSync (fun () -> click (buttonOf (page.Child "a") "inc"))
                  Expect.isTrue ((text (page.Child "a")).Contains "Count 1") "the first-party child's message arrived"
                  Expect.isFalse (gated.Contains scope) "without the host's gate being asked for it"

                  // Another counter's tree: the same shape as the child's, and not the tree its placement recorded.
                  let otherTree: Node<obj> = (TreeView.map box ((counter "Other").View 0)).Tree
                  let other = Recorder(fun s -> if s = scope then Some otherTree else None)

                  let bubbled = ResizeArray<obj>()

                  drawMount
                      other
                      scope
                      (Some(fun message ->
                          bubbled.Add message
                          Action.Chain []))
                      (fun container ->
                          flushSync (fun () -> click (buttonOf container "inc"))

                          Expect.isTrue
                              (gated.Contains scope)
                              "a tree under its scope drawn by another runtime is gated"

                          Expect.equal bubbled.Count 0 "and the gate dropped its message"))

          testCase "a mount naming a live child's scope inside an unprivileged guest draws the empty state"
          <| fun () ->
              withPage "nesting" [ "a" ] (Recorder noGuests) (fun page ->
                  let scope = page.Host.ScopeOf("a", 1)

                  let nesting: Node<obj> =
                      Fuaran.mount
                          "nested"
                          { ScopeId = scope
                            Inputs = None
                            Channel = Fuaran.guestOutChannel
                            OnBubble = None
                            Capabilities = [] }

                  let recorder = Recorder(fun s -> if s = "foreign-nest" then Some nesting else None)

                  Expect.isTrue ((text (page.Child "a")).Contains "Child A") "the child is live on its host's page"

                  drawMount (Children.runtime recorder) "foreign-nest" None (fun container ->
                      Expect.isFalse (isNull (mountIn container scope)) "the guest's nested mount is placed"
                      Expect.isFalse ((text container).Contains "Child A") "but the child is not drawn inside it"

                      Expect.isTrue
                          ((text (mountIn container scope)).Contains "guest loader not attached")
                          "it draws the mount's empty state: an unprivileged guest loads no guest")) ]
#endif
