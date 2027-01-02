module FableRender.TreeViewMountTests

// ============================================================================
//  Phase 3175 — `Fuaran.UI.MVU`'s mount and its draw function, on a mounted
//  page.
//
//  A component whose `View` returns a `TreeView` is mounted with
//  `Live.trees`, exactly as an application mounts one: the real
//  `Fuaran.MVU` runtime, `Fuaran.MVU.React`'s mount and React's root. Every
//  claim reads the DOM a commit produced, and each commit is synchronous
//  (`flushSync`). Unreachable on .NET, where the renderer's elements do not
//  build, so the view value's laws are in `src/Fuaran.UI.MVU.Tests` and the
//  claims about the drawn page are here.
//
//  The draft claim has its observation beside it: the model never holds the
//  draft (every view's sources give the field's key the empty value, and typing
//  sends no message), and the redraw is shown to have happened (the counter
//  moved), so the draft surviving it is the renderer's store doing what the
//  package says it does, not a redraw that did not occur. Drawn through
//  `renderWithSources` instead, the same case goes red at its first assertion
//  after typing (checked by hand when this suite was written).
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

type private Msg =
    | Increment
    | Child of Msg

type private Model = { Count: int }

[<Emit("(() => { const d = document.createElement('div'); d.id = $0; document.body.appendChild(d); return d; })()")>]
let private containerWithId (id: string) : obj = jsNative

[<Emit("$0.textContent")>]
let private text (el: obj) : string = jsNative

/// The clickable control the renderer drew for the node `nodeId`: the element carrying the node id when it is a
/// button, else the button inside it.
[<Emit("""(() => {
  const at = $0.querySelector('[data-fuaran-node-id="' + $1 + '"]');
  if (at == null) return null;
  return at.tagName === 'BUTTON' ? at : at.querySelector('button');
})()""")>]
let private buttonOf (container: obj) (nodeId: string) : obj = jsNative

[<Emit("$0.querySelector('input')")>]
let private inputIn (container: obj) : obj = jsNative

[<Emit("$0.value")>]
let private valueOf (input: obj) : string = jsNative

[<Emit("$0.click()")>]
let private click (el: obj) : unit = jsNative

/// Type `value` into `input` as a reader does: through the native setter React's value tracker watches, then the
/// `input` event React's `onChange` listens for.
[<Emit("""(() => {
  const proto = Object.getPrototypeOf($0);
  Object.getOwnPropertyDescriptor(proto, 'value').set.call($0, $1);
  $0.dispatchEvent(new ($0.ownerDocument.defaultView.Event)('input', { bubbles: true }));
})()""")>]
let private typeInto (input: obj) (value: string) : unit = jsNative

[<Import("createElement", "react")>]
let private createElement: System.Func<obj, obj, obj, obj> = jsNative

/// The page a counter draws: the count, a button that increments it, and a text field bound to `draftKey` with no
/// change handler, so its value is the renderer's store's to hold.
let private counterTree (draftKey: string) (model: Model) : Node<Msg> =
    Fuaran.stack
        "counter"
        { Defaults.stack with
            Children =
                [ Fuaran.heading
                      "count"
                      { Defaults.heading with
                          Text = TextSource.Literal(sprintf "Count %d" model.Count) }
                  Fuaran.button
                      "inc"
                      { Defaults.button with
                          Label = TextSource.Literal "Increment"
                          OnClick = Some(Action.dispatch Increment) }
                  Fuaran.form
                      "draft-form"
                      { Defaults.form with
                          Fields =
                              [ { Defaults.formField with
                                    Id = draftKey
                                    Label = TextSource.Literal "Draft"
                                    Kind =
                                        FormFieldKind.Text(
                                            Some(FieldValue.ofText (Binding.State(draftKey, Some ""))),
                                            None
                                        ) } ] } ] }

/// The counter's page with a text beside the field reading the same State key: the field writes the key, the text
/// only reads it.
let private echoTree (draftKey: string) (model: Model) : Node<Msg> =
    Fuaran.stack
        "echo-page"
        { Defaults.stack with
            Children =
                [ counterTree draftKey model
                  Fuaran.heading
                      "echo"
                      { Defaults.heading with
                          Text = TextSource.Bound(Binding.State(draftKey, Some "")) } ] }

[<Emit("$0.querySelector('[data-fuaran-node-id=\"echo\"]')")>]
let private echoIn (container: obj) : obj = jsNative

let private interpreter: Interpreter<Msg, NoEffect, NoResource> =
    Interpreter.create [] (fun NoEffect -> failwith "no effects") (fun _ NoResource -> failwith "no resources")

/// A counter mounted through `Live.trees` at a container of its own, drawing `page`. `updates` counts the messages
/// `update` saw.
type private Counter(name: string, page: string -> Model -> Node<Msg>) =
    let draftKey = "tree-view-mount-" + name
    let container = containerWithId ("tree-view-mount-" + name)
    let updates = ResizeArray<Msg>()

    let update (msg: Msg) (model: Model) : Model * Step<Msg, NoEffect> list =
        updates.Add msg

        match msg with
        | Increment -> { Count = model.Count + 1 }, []
        | Child _ -> model, []

    // The view's sources give the field's key the empty value on every model: the model never holds a draft.
    let sources: BindingResolver.BindingSources =
        { BindingResolver.empty with
            State = Map.ofList [ draftKey, ("" :> obj) ] }

    let view (model: Model) : TreeView<Msg> =
        TreeView.create sources (page draftKey model)

    let app: Component<unit, Model, Msg, NoEffect, NoResource, TreeView<Msg>> =
        Component.plain (fun () -> { Count = 0 }, []) update (fun _ -> Map.empty) view

    let mutable mounted = None

    do
        flushSync (fun () ->
            mounted <-
                Some(
                    Live.trees
                        ("tree-view-mount-" + name)
                        Fresh
                        (Host.create (fun () -> 0L) 0UL ignore)
                        app
                        interpreter
                        ()
                ))

    member _.DraftKey = draftKey
    member _.Container = container
    member _.Updates = List.ofSeq updates
    member _.Model = mounted.Value.Runtime.Model

    member _.Close() =
        flushSync (fun () -> mounted.Value.Unmount())
        removeContainer container

let private withPage (name: string) (page: string -> Model -> Node<Msg>) (body: Counter -> unit) =
    let m = Counter(name, page)

    try
        body m
    finally
        m.Close()

let private withCounter (name: string) (body: Counter -> unit) = withPage name counterTree body

let tests =
    testList
        "Fuaran.UI.MVU mount (Phase 3175)"
        [ testCase "a mounted component draws its first view"
          <| fun () ->
              withCounter "first" (fun m ->
                  Expect.isTrue ((text m.Container).Contains "Count 0") "the Init model's view is on the page"
                  Expect.isFalse (isNull (buttonOf m.Container "inc")) "with its button"
                  Expect.isFalse (isNull (inputIn m.Container)) "and its text field")

          testCase "a dispatched action reaches update and the next view is drawn"
          <| fun () ->
              withCounter "dispatch" (fun m ->
                  flushSync (fun () -> click (buttonOf m.Container "inc"))
                  Expect.equal m.Updates [ Increment ] "the click's message reached update, once"
                  Expect.equal m.Model.Count 1 "and update ran"
                  Expect.isTrue ((text m.Container).Contains "Count 1") "and the next view is on the page"
                  Expect.isFalse ((text m.Container).Contains "Count 0") "in place of the first")

          testCase "a bound control keeps its draft across a redraw that does not change its binding"
          <| fun () ->
              withCounter "draft" (fun m ->
                  Expect.equal
                      (valueOf (inputIn m.Container))
                      ""
                      "the field starts at the value the view's sources give it"

                  flushSync (fun () -> typeInto (inputIn m.Container) "half a thought")
                  Expect.equal (valueOf (inputIn m.Container)) "half a thought" "the field shows what was typed"

                  Expect.equal
                      (StateStore.get m.DraftKey |> Option.map string)
                      (Some "half a thought")
                      "held in the renderer's store, under the field's key"

                  Expect.equal m.Updates [] "typing sent no message: the model holds no draft"

                  flushSync (fun () -> click (buttonOf m.Container "inc"))
                  Expect.isTrue ((text m.Container).Contains "Count 1") "the component redrew from a new model"

                  Expect.equal
                      (valueOf (inputIn m.Container))
                      "half a thought"
                      "and the field kept its draft across the redraw")

          testCase "a text bound to a typed field's state key re-renders under the tree mount"
          <| fun () ->
              withPage "echo" echoTree (fun m ->
                  Expect.isFalse (isNull (echoIn m.Container)) "the text reading the field's key is on the page"
                  Expect.equal (text (echoIn m.Container)) "" "and starts at the value the view's sources give the key"

                  flushSync (fun () -> typeInto (inputIn m.Container) "typed here")
                  Expect.equal (valueOf (inputIn m.Container)) "typed here" "the field shows what was typed"

                  Expect.equal
                      (StateStore.get m.DraftKey |> Option.map string)
                      (Some "typed here")
                      "held in the renderer's store, under the field's key"

                  Expect.equal m.Updates [] "typing sent no message: no redraw from a new model"
                  Expect.equal (text (echoIn m.Container)) "typed here" "and the text reading that key shows it")

          testCase "the draw function returns an element a hand-written host can place"
          <| fun () ->
              let container = newContainer ()
              let root = createRoot container
              let dispatched = ResizeArray<Msg>()

              let child =
                  TreeView.create BindingResolver.empty (counterTree "tree-view-mount-placed" { Count = 7 })
                  |> TreeView.map Child

              // A host written by hand: its own element, with the child's drawn tree placed inside it.
              let page =
                  createElement.Invoke(
                      box "section",
                      box {| id = "hand-written-host" |},
                      box (TreeMount.draw child dispatched.Add)
                  )

              try
                  flushSync (fun () -> rootRender root (unbox<RenderedElement> page))

                  let host = Browser.Dom.document.getElementById "hand-written-host"
                  Expect.isFalse (isNull (box host)) "the host's own element is on the page"
                  Expect.isTrue ((text host).Contains "Count 7") "with the child's tree drawn inside it"

                  flushSync (fun () -> click (buttonOf host "inc"))

                  Expect.equal
                      (List.ofSeq dispatched)
                      [ Child Increment ]
                      "and the child's action reaches the host, mapped"
              finally
                  flushSync (fun () -> rootUnmount root)
                  removeContainer container ]
#endif
