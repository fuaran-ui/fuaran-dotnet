# Fuaran.UI.MVU

Fuaran UI on the [Fuaran.MVU](https://www.nuget.org/packages/Fuaran.MVU) runtime: a component whose view returns a
Fuaran UI tree is mounted directly, with no element bridge written by the application.

A component's `View` returns a `TreeView`: the `Node` tree, and the binding sources its bindings read. The
application never holds a React element.

```fsharp
open Fuaran.MVU
open Fuaran.MVU.React
open Fuaran.UI
open Fuaran.UI.MVU

let view (model: Model) : TreeView<Msg> = TreeView.create (sources model) (tree model)

let app = Component.plain init update (fun _ -> Map.empty) view
Live.trees "app-root" Fresh (Fuaran.MVU.Browser.Live.host ignore) app interpreter () |> ignore
```

`Live.trees` mounts the component as `Fuaran.MVU.React`'s `Live.elements` mounts one whose view is an element: fresh,
or over server-rendered markup with `Hydrate`, and hot-reloaded under the container's id in a development build.

## The surface

| Member | What it is |
|---|---|
| `TreeView<'msg>` | The view value: `.Tree` (a `Node<'msg>`) and `.Sources` (`BindingSources`). Sealed, with no equality. |
| `TreeView.create sources tree` | A view of `tree` whose bindings read `sources`. |
| `TreeView.ofTree tree` | A view of `tree` that reads no host data. |
| `TreeView.map f view` | The view whose every action dispatches `f` of what it dispatched before (`Node.mapMsg`), over the same sources. |
| `Live.trees id attach host comp interpreter flags` | Mount a component whose view is a `TreeView` at the element with id `id`. |
| `Live.treesWith configure id …` | The same, drawn under the render context `configure` makes (a runtime, a policy, a telemetry sink). |
| `TreeMount.draw view dispatch` | The React element that draws `view`. |
| `TreeMount.drawWith configure view dispatch` | The same, under the render context `configure` makes. |
| `TreeMount.options container configure host` | `Fuaran.MVU.React` mount options for a component whose view is a `TreeView`, for a host that calls `Mount.mount` itself. |

`TreeView.map` obeys two laws: `map id` changes nothing, and `map (f >> g)` is `map f >> map g`. It leaves the
sources untouched.

## Control state stays in the renderer

A text field's draft, a disclosure's open flag and the like are not moved into the model. The view is drawn through
the renderer's state-reactive entry (`Render.renderStateReactiveWith`): a control with no change handler writes its
value to the renderer's store as it is used, the nodes that read that key redraw on the write, and every redraw reads
the store over the view's sources. A redraw from a model that never held the draft does not take it away.

## A host still on the element bridge

`TreeMount.draw` is the one place an element appears in this package's surface. A host whose view is still an
`ElementView` can place a converted component's view inside its own element during a migration:

```fsharp
let hostView (model: Model) (dispatch: Msg -> unit) =
    Html.section [ TreeMount.draw (TreeView.map ChildMsg (childView model.Child)) dispatch |> unbox ]
```

## Not here

- **Governed mode.** `TreeView` does not carry `Fuaran.MVU.React`'s governed mark, and nothing here claims the
  renderer runs governed.
- **A runtime.** `Live.trees` draws under the renderer's default context, whose diagnostic runtime makes a
  navigation, a call or a clipboard write inert. A host that needs them supplies its runtime with `Live.treesWith`.

Apache-2.0 licensed.
