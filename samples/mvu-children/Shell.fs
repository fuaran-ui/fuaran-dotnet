/// The shell (Phase 3178): a component on the `Fuaran.MVU` loop whose route is the browser's address, with three
/// children registered by MANIFEST alone. A child's body is linked on its first visit, through a dynamic import of
/// the child's module, and its tree is placed in the shell's tree by `Children.placeLinked`.
///
/// Nothing here names a child's types or calls into a child's module except the three `importValueDynamic` calls in
/// `loadBody`, so a bundler can put each child in a chunk of its own.
module MvuChildren.Shell

open Fable.Core
open Fable.Core.JsInterop
open Fuaran.ClientEffects
open Fuaran.MVU
open Fuaran.MVU.Browser
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.MVU

// ─── The shell's types ──────────────────────────────────────────────────────

type Msg =
    /// A message for a child: its id, its incarnation and its value, never the value alone.
    | ChildMsg of ChildValue
    /// The answer to a load of a child's body.
    | LoadAnswer of ChildLoad
    /// A navigation button: go to the child with this id.
    | Go of string
    /// The browser's address changed (the back or forward button, or an edited hash).
    | AddressChanged of href: string
    /// A standard answer the shell does not act on.
    | Ignored of StandardAnswer

type Effect =
    | Browser of StandardEffect
    | ChildEffect of ChildValue
    | LoadChild of string

type Resource =
    | Address of StandardResource
    | ChildResource of ChildValue

type Model =
    { Route: string
      Children: ChildrenState
      Links: ChildLinks }

// ─── The children: a manifest each, and the dynamic import of each body ─────

/// The children in navigation order, each with its label in the shell's navigation.
let private childNav =
    [ "counter", "Counter"; "clock", "Clock"; "sketch", "Sketch pad" ]

let private manifests =
    [ ChildManifest.usingHost "counter" []
      // The clock lists the browser's repeating timer as a resource, so its manifest names that host kind.
      ChildManifest.usingHost "clock" [ Standard.EveryKind ]
      ChildManifest.usingHost "sketch" [] ]

[<Emit("$0.then($1, function (e) { $2(String(e)); })")>]
let private settle (loading: JS.Promise<'a>) (loaded: 'a -> unit) (failed: string -> unit) : unit = jsNative

/// The loader: the body of child `id`, from its own chunk. Each `importValueDynamic` takes the child module's value
/// directly, which Fable emits as `import("./<Child>.js").then(m => m.body)`.
let private loadBody: ChildLoader<unit, TreeView<obj>> =
    fun id answer ->
        let linked (body: ChildBody<unit, TreeView<obj>>) = answer (Ok body)
        let failed (reason: string) = answer (Error reason)

        match id with
        | "counter" -> settle (importValueDynamic Counter.body) linked failed
        | "clock" -> settle (importValueDynamic Clock.body) linked failed
        | "sketch" -> settle (importValueDynamic Sketch.body) linked failed
        | other -> failed (sprintf "no child is registered as %s" other)

let private cases: ChildCases<Msg, Effect, Resource> =
    { Msg = ChildMsg
      TryMsg =
        function
        | ChildMsg value -> Some value
        | _ -> None
      Effect = ChildEffect
      TryEffect =
        function
        | ChildEffect value -> Some value
        | _ -> None
      Resource = ChildResource
      TryResource =
        function
        | ChildResource value -> Some value
        | _ -> None }

let private loadCases: LoadCases<Msg, Effect> =
    { Msg = LoadAnswer
      TryMsg =
        function
        | LoadAnswer load -> Some load
        | _ -> None
      Effect = LoadChild
      TryEffect =
        function
        | LoadChild id -> Some id
        | _ -> None }

let private linking: Linking<unit, Model, Msg, Effect, Resource, TreeView<obj>> =
    Composition.create
        { Cases = cases
          Registrations = manifests |> List.map ChildRegistration.manifestOnly
          Get = fun model -> model.Children
          Set = fun children model -> { model with Children = children }
          Flags = fun _ _ -> ()
          Admit = fun _ _ -> true
          OnUninitialised = Refuse
          OnInitFailed = fun _ _ -> [] }
    |> Linking.create
        loadCases
        (fun model -> model.Links)
        (fun links model -> { model with Links = links })
        (ChildTable())

// ─── The route ──────────────────────────────────────────────────────────────

/// The child an address names: `#/<id>` for a registered id, else none (`""`, the shell's own page).
let private routeOf (href: string) : string =
    match href.IndexOf "#/" with
    | -1 -> ""
    | at ->
        let id = href.Substring(at + 2)

        if childNav |> List.exists (fun (known, _) -> known = id) then
            id
        else
            ""

/// Show child `id`: initialise it on its first visit, which asks for its body when the body is not linked yet. A
/// child already initialised keeps its model (and its incarnation), and one whose body is on its way is left to it.
let private visit (id: string) (model: Model) : Model * Step<Msg, Effect> list =
    let model = { model with Route = id }

    if id = "" then
        model, []
    else
        match Composition.status linking.Composition id model, Linking.status linking id model with
        | Ready _, _
        | _, Some(Requested _) -> model, []
        | _ -> Linking.initChild linking id model

// ─── The component ──────────────────────────────────────────────────────────

let private init (href: string) : Model * Step<Msg, Effect> list =
    visit
        (routeOf href)
        { Route = ""
          Children = ChildrenState.empty
          Links = ChildLinks.empty }

let private update (stamp: Stamp) (msg: Msg) (model: Model) : Model * Step<Msg, Effect> list =
    match Linking.step linking stamp msg model with
    | Some stepped -> stepped
    | None ->
        match msg with
        | Go id when id = model.Route -> model, []
        | Go id ->
            let model', steps = visit id model
            model', Do(Browser(Client(PushState("#/" + id)))) :: steps
        | AddressChanged href -> visit (routeOf href) model
        | ChildMsg _
        | LoadAnswer _
        | Ignored _ -> model, []

/// The address listener always; a child's own resources (the clock's timer) only while that child is shown.
let private resources (model: Model) : Map<ResourceKey, Resource> =
    Linking.resources linking (fun model id -> model.Route = id) model
    |> Map.add (ResourceKey.constant "address") (Address(Location "address"))

let private navButton (id: string, label: string) : Node<Msg> =
    Fuaran.button
        ("nav-" + id)
        { Defaults.button with
            Label = TextSource.Literal label
            OnClick = Some(Action.dispatch (Go id)) }

/// Every child's scope is formed under this host's name.
let private host = ChildHost "shell"

let private view (model: Model) : TreeView<Msg> =
    let content =
        match model.Route with
        | "" -> Fuaran.text "shell-home" "Choose a child. Each one's code is fetched on its first visit."
        | id ->
            match Linking.status linking id model with
            | Some(LinkFailed reason) -> Fuaran.text "shell-failed" (sprintf "The child could not be loaded: %s" reason)
            | _ -> Children.placeLinked host linking id model

    Fuaran.stack
        "shell"
        { Defaults.stack with
            Children =
                [ Fuaran.heading
                      "shell-title"
                      { Defaults.heading with
                          Level = 1
                          Text = TextSource.Literal "Three children, each loaded on first visit" }
                  Fuaran.stack
                      "shell-nav"
                      { Defaults.stack with
                          Children = childNav |> List.map navButton }
                  content ] }
    |> TreeView.ofTree

/// The shell, its flags the browser's address when the page loads.
let app: Component<string, Model, Msg, Effect, Resource, TreeView<Msg>> =
    { Init = init
      Update = update
      Resources = resources
      View = view }

let private answer (standard: StandardAnswer) : Msg =
    match standard with
    | LocationChanged href -> AddressChanged href
    | other -> Ignored other

/// The shell's interpreter: the standard browser vocabulary for the address and the history push, the children's
/// manifests, their effects and resources routed to their bodies, and the load kind performed by `loadBody`.
let interpreter: Interpreter<Msg, Effect, Resource> =
    Interpreter.create [] (fun _ -> invalidOp "every effect is routed above") (fun _ _ ->
        invalidOp "every resource is routed above")
    |> StandardInterpreter.embed
        (Fuaran.MVU.Browser.Live.dom ())
        answer
        (function
        | Browser standard -> Some standard
        | _ -> None)
        (function
         | Address standard -> Some standard
         | _ -> None)
    |> Linking.interpreter linking loadBody
