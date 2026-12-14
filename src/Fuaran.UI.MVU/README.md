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

## Children placed in their host's tree

A host whose children are composed with `Fuaran.MVU`'s `Composition` (or loaded on demand with `Linking`) places
each child's tree in its own with `Children.place`. The child is drawn through the renderer's existing `Mount` node,
under a scope of its own, reading its own binding sources; each message it dispatches comes back to the host as the
host's child case, carrying the child's id and incarnation.

```fsharp
let host = ChildHost "page"                       // once per host page
Children.install ()                               // once, after any guest seam of the host's own
let runtime = Children.runtime hostRuntime        // once: the runtime the host draws under

let view (model: Model) : TreeView<Msg> =
    TreeView.create (sources model) (Fuaran.stack "page" { Defaults.stack with
        Children = [ Children.place host composition "a" model
                     Children.place host composition "b" model ] })

Live.treesWith (fun ctx -> { ctx with Runtime = runtime }) "app-root" Fresh (Fuaran.MVU.Browser.Live.host ignore) app interpreter ()
```

The children are registered with their views mapped to `TreeView<obj>`
(`ChildRegistration.mapView (TreeView.map box)`).

| Member | What it is |
|---|---|
| `ChildHost(name)` | The children of one host page; its name (non-empty, no `:`) is part of every scope id it forms. |
| `host.ScopeOf(id, incarnation)` | The scope a child is drawn under: `mvu-child:<host>:<id>#<incarnation>`. |
| `Children.place host comp id model` | The `Mount` node placing child `id` as `model` holds it. |
| `Children.placeLinked host linking id model` | The same, for a child whose body may be loaded on demand. |
| `Children.placeView host cases id incarnation view` | The same, from a child's incarnation and current view. |
| `Children.runtime inner` | The runtime that loads a live child's current tree for its scope, and is `inner` otherwise. |
| `Children.install ()` | Install the guest seam and the guest-sources hook, each composed over the one before it. Idempotent. |

**Scoping.** Two children binding one state key hold separate values, and their host a third, because each child's
controls write to its own scope's store. The incarnation is part of the scope, so a child dropped and initialised again
starts from its seed; the old scope's store is disposed when the child is next placed.

**What a child is granted.** A child that is live AND drawn under the loader itself is granted its host's runtime
(its navigation and calls run as its host's would), and its messages pass the host's own bubble gate unfiltered. Its
own binding sources are read only by the tree its placement recorded, by reference. Its channel stays out-only. Any
other guest, including another tree drawn under a live child's scope by a runtime that is not the loader, is decided
by the seam the host installed before the adapter, or is unprivileged with none. Draw under the loader itself, not a
runtime wrapping it: a wrapped loader is not the loader, and its children are unprivileged. A child that is not live
draws the mount's empty state. See SANITIZATION.md, "The `Mount` boundary".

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
