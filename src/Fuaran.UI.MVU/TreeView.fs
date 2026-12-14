namespace Fuaran.UI.MVU

// ============================================================================
//  Phase 3175 — a component's view is a tree.
//
//  The value a `Fuaran.MVU` component's `View` returns when its view is a Fuaran
//  UI tree: the tree, and the binding sources its bindings read. It is data: no
//  element, no dispatch, nothing drawn. `Mount.fs` draws it.
//
//  The plain tier. The value does not carry the runtime's governed mark
//  (`Fuaran.MVU.React.IGovernedView`), and nothing here claims the renderer runs
//  in governed mode.
// ============================================================================

open Fuaran.UI
open Fuaran.UI.Types

/// A component's view as a tree: the `Node` tree it draws and the `BindingSources` that tree's bindings read
/// (its query results, its state seeds, its locale). Control state a reader writes as it uses the page (a text
/// field's draft, a disclosure's open flag) is not here: it stays in the renderer's own store.
///
/// Sealed, so a member it gains later is an addition. It has no equality: a tree carries closures, and so do the
/// sources.
[<Sealed; NoEquality; NoComparison>]
type TreeView<'msg>(tree: Node<'msg>, sources: BindingSources) =

    /// The tree.
    member _.Tree: Node<'msg> = tree

    /// The binding sources the tree's bindings read.
    member _.Sources: BindingSources = sources

[<RequireQualifiedAccess>]
module TreeView =

    /// A view of `tree`, whose bindings read `sources`.
    let create (sources: BindingSources) (tree: Node<'msg>) : TreeView<'msg> = TreeView(tree, sources)

    /// A view of `tree` whose bindings read no host data: every binding resolves to its default, or to what the
    /// renderer's own store holds.
    let ofTree (tree: Node<'msg>) : TreeView<'msg> = TreeView(tree, BindingSources.empty)

    /// The view whose every action dispatches `f` of the message it dispatched before (`Node.mapMsg`), reading the
    /// same sources. `map id` draws what the view drew, and `map (f >> g)` what `map f >> map g` does.
    ///
    /// Inline, and free of any type test, so a caller that erases a child's message type above it still compiles
    /// under Fable against the concrete types.
    let inline map ([<InlineIfLambda>] f: 'a -> 'b) (view: TreeView<'a>) : TreeView<'b> =
        TreeView(Node.mapMsg f view.Tree, view.Sources)
