namespace Fuaran.UI.MVU

// ============================================================================
//  Phase 3175 — the mount for a component whose view is a tree, and the draw
//  function beneath it.
//
//  The draw function is the only place an element appears in this package's
//  surface: it is what the mount hands `Fuaran.MVU.React` as its `ToElement`,
//  and it is public so a host still on the element bridge
//  (`ElementView.ofView`) can place a converted component's view during a
//  migration.
//
//  It draws through the renderer's state-reactive entry
//  (`Render.renderStateReactiveWith`), not `renderWithSources`. That is what
//  keeps control state in the renderer's store: a text field's draft is written
//  to the store as it is typed, a reader of that key re-renders on the write,
//  and every redraw reads the store over the view's sources, so a redraw from a
//  model that never held the draft does not take it away.
// ============================================================================

open Fable.React
open Fuaran.MVU
open Fuaran.MVU.React
open Fuaran.UI.Renderer

/// Drawing a `TreeView` as an element.
[<RequireQualifiedAccess>]
module TreeMount =

    /// The element that draws `view`, dispatching each action's message to `dispatch`, under the render context
    /// `configure` makes of the renderer's default one (`{ ctx with Runtime = …; Policy = … }`). `configure` should
    /// be a value the host holds, not one it builds per call, and it cannot set `Sources`: the view's sources, with
    /// the renderer's live stores laid over them, are what every render reads.
    let drawWith
        (configure: Render.RenderContext<'msg> -> Render.RenderContext<'msg>)
        (view: TreeView<'msg>)
        (dispatch: 'msg -> unit)
        : ReactElement =
        // The renderer's element is a React element at run time; the identity cast gives it Fable.React's type.
        Render.renderStateReactiveWith configure view.Sources dispatch view.Tree
        |> unbox<ReactElement>

    /// `drawWith` under the renderer's default context: the diagnostic runtime, so a navigation, a call or a
    /// clipboard write is inert until the host supplies a runtime through `drawWith`.
    let draw (view: TreeView<'msg>) (dispatch: 'msg -> unit) : ReactElement = drawWith id view dispatch

    /// `Fuaran.MVU.React`'s mount options for a component whose view is a tree, drawn by `drawWith configure`.
    let options
        (container: obj)
        (configure: Render.RenderContext<'msg> -> Render.RenderContext<'msg>)
        (host: Host<'model, 'msg, 'effect, 'resource, TreeView<'msg>>)
        : MountOptions<'model, 'msg, 'effect, 'resource, TreeView<'msg>> =
        Mount.options container (drawWith configure) host

/// The live mount of a component whose view is a tree, in the browser. Every function is inline, as
/// `Fuaran.MVU.React.Live`'s are: React is imported in the module that calls them.
[<RequireQualifiedAccess>]
module Live =

    /// `trees` under the render context `configure` makes of the renderer's default one (see `TreeMount.drawWith`).
    let inline treesWith
        (configure: Render.RenderContext<'msg> -> Render.RenderContext<'msg>)
        (containerId: string)
        (attach: Attach)
        (host: Host<'model, 'msg, 'effect, 'resource, TreeView<'msg>>)
        (comp: Component<'flags, 'model, 'msg, 'effect, 'resource, TreeView<'msg>>)
        (interpreter: Interpreter<'msg, 'effect, 'resource>)
        (flags: 'flags)
        : Mounted<'flags, 'model, 'msg, 'effect, 'resource, TreeView<'msg>> =
        Mount.mount
            (Fuaran.MVU.React.Live.binding ())
            { TreeMount.options (Fuaran.MVU.React.Live.container containerId) configure host with
                Attach = attach
                HotKey = Some containerId
                Shape = Fuaran.MVU.React.Live.shapeOf<'model> () }
            comp
            interpreter
            flags

    /// Mount a component whose view is a tree at the element with id `containerId`, as `Fuaran.MVU.React.Live.elements`
    /// mounts one whose view is an element: fresh, or over server-rendered markup with `Hydrate`, and hot-reloaded
    /// under `containerId` in a development build. The view is drawn under the renderer's default context.
    let inline trees
        (containerId: string)
        (attach: Attach)
        (host: Host<'model, 'msg, 'effect, 'resource, TreeView<'msg>>)
        (comp: Component<'flags, 'model, 'msg, 'effect, 'resource, TreeView<'msg>>)
        (interpreter: Interpreter<'msg, 'effect, 'resource>)
        (flags: 'flags)
        : Mounted<'flags, 'model, 'msg, 'effect, 'resource, TreeView<'msg>> =
        treesWith id containerId attach host comp interpreter flags
