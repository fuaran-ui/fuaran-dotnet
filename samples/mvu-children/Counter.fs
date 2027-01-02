/// The counter child (Phase 3178). Its body is reached only through the dynamic import in `Shell.fs`, so this file
/// and what only it uses land in a chunk of their own. The count lives in the child's model, so it survives a visit
/// elsewhere: the shell keeps the child initialised when the address moves on.
module MvuChildren.Counter

open Fuaran.MVU
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.MVU

type Msg =
    | Increment
    | Decrement
    | Reset

let private update (msg: Msg) (count: int) : int * Step<Msg, NoEffect> list =
    match msg with
    | Increment -> count + 1, []
    | Decrement -> count - 1, []
    | Reset -> 0, []

let private button (id: string) (label: string) (msg: Msg) : Node<Msg> =
    Fuaran.button
        id
        { Defaults.button with
            Label = TextSource.Literal label
            OnClick = Some(Action.dispatch msg) }

let private view (count: int) : TreeView<Msg> =
    Fuaran.stack
        "counter"
        { Defaults.stack with
            Children =
                [ Fuaran.heading
                      "counter-title"
                      { Defaults.heading with
                          Level = 2
                          Text = TextSource.Literal "The counter child" }
                  Fuaran.text "counter-value" (sprintf "The count is %d." count)
                  button "counter-increment" "Increment the count" Increment
                  button "counter-decrement" "Decrement the count" Decrement
                  button "counter-reset" "Reset the count" Reset ] }
    |> TreeView.ofTree

let private counter: Component<unit, int, Msg, NoEffect, NoResource, TreeView<Msg>> =
    Component.plain (fun () -> 0, []) update (fun _ -> Map.empty) view

/// The body the shell's loader links under the id `counter`: erased HERE, where the message type is concrete, so the
/// erasure's type test is decided against `Msg` (an erasure inside a generic function is false under Fable).
let body: ChildBody<unit, TreeView<obj>> =
    ChildBody.erasePlain counter |> ChildBody.mapView (TreeView.map box)
