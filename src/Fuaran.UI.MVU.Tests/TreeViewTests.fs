module Fuaran.UI.MVU.Tests.TreeViewTests

// ============================================================================
//  Phase 3175 — the laws of `TreeView.map`, on .NET.
//
//  A tree carries closures, so two trees are compared by what can be observed of
//  them: their canonical encoding (every node, every binding, every action's
//  shape) and the messages their actions dispatch, read from every action slot
//  the fixture fills — a button's click, a form's submit, a field's change
//  closure, a modal's dismissal — through every nested `Chain` and `Confirm`.
//  The sources are compared by reference, because mapping must hand on the very
//  value it was given.
// ============================================================================

open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.MVU

type private Msg =
    | Inc
    | Dec
    | Typed of string
    | Submitted
    | Dismissed
    | Confirmed
    | Cancelled

/// A tree with an action in each slot kind, nested inside the containers a page nests them in.
let private fixture: Node<Msg> =
    let textField =
        { Defaults.formField with
            Id = "name"
            Label = TextSource.Literal "Name"
            Kind =
                FormFieldKind.Text(
                    Some(FieldValue.ofText (Binding.State("name", Some ""))),
                    Some(FieldChange.ofText (fun (s: string) -> Action.dispatch (Typed s)))
                ) }

    Fuaran.stack
        "root"
        { Defaults.stack with
            Children =
                [ Fuaran.button
                      "inc"
                      { Defaults.button with
                          Label = TextSource.Literal "+"
                          OnClick = Some(Action.dispatch Inc) }
                  Fuaran.tabs
                      "tabs"
                      { Defaults.tabs with
                          Children =
                              [ Fuaran.button
                                    "both"
                                    { Defaults.button with
                                        Label = TextSource.Literal "+-"
                                        OnClick = Some(Action.chain [ Action.dispatch Inc; Action.dispatch Dec ]) }
                                Fuaran.button
                                    "ask"
                                    { Defaults.button with
                                        Label = TextSource.Literal "?"
                                        OnClick =
                                            Some(
                                                Action.Confirm(
                                                    TextSource.Literal "Sure?",
                                                    Action.dispatch Confirmed,
                                                    Some(Action.dispatch Cancelled)
                                                )
                                            ) } ] }
                  Fuaran.form
                      "form"
                      { Defaults.form with
                          Fields = [ textField ]
                          OnSubmit = Action.dispatch Submitted }
                  Fuaran.modal
                      "modal"
                      { Defaults.modal with
                          OnDismiss = Some(Action.dispatch Dismissed)
                          Children =
                              [ Fuaran.button
                                    "dec"
                                    { Defaults.button with
                                        Label = TextSource.Literal "-"
                                        OnClick = Some(Action.dispatch Dec) } ] } ] }

let private sources: BindingSources =
    { BindingSources.empty with
        State = Map.ofList [ "name", ("Ada" :> obj) ] }

let private view: TreeView<Msg> = TreeView.create sources fixture

// `Action.Dispatch` is the in-process message case, obsolete only as a reminder that it has no wire projection;
// reading it is what the laws are about.
#nowarn "44"

/// Every message an action in `tree` dispatches, in preorder, with each change closure invoked on one value.
let rec private messages (tree: Node<'m>) : 'm list =
    let ofAction (action: Action<'m>) : 'm list =
        Generated.Action.fold
            (fun found a ->
                match a with
                | Action.Dispatch msg -> found @ [ msg ]
                | _ -> found)
            []
            action

    let here =
        match tree.Kind with
        | NodeKind.Button s ->
            (s.OnClick |> Option.map ofAction |> Option.defaultValue [])
            @ (s.Menu |> List.collect (fun m -> ofAction m.Action))
        | NodeKind.Form s ->
            (s.Fields
             |> List.collect (fun field ->
                 match Generated.FormFieldKind.onChange field.Kind with
                 | Some change -> ofAction (change (JStr "typed"))
                 | None -> []))
            @ ofAction s.OnSubmit
        | NodeKind.Modal s -> s.OnDismiss |> Option.map ofAction |> Option.defaultValue []
        | _ -> []

    here @ (StructuralQuery.children tree |> List.collect messages)

let private encoding (view: TreeView<'m>) : string = Generated.encodeNode view.Tree

let private label (msg: Msg) : string = sprintf "%A" msg

[<Tests>]
let tests =
    testList
        "Fuaran.UI.MVU — TreeView.map (Phase 3175)"
        [ test "the fixture reaches every slot it is built to exercise" {
              // The laws below are only as strong as the set they range over: a walk that found nothing would
              // pass every one of them. A confirmation's `onCancel` comes before its `onConfirm`: the generated
              // fold visits each value where its bytes start, and that key sorts first.
              Expect.equal
                  (messages fixture)
                  [ Inc
                    Inc
                    Dec
                    Cancelled
                    Confirmed
                    Typed "typed"
                    Submitted
                    Dismissed
                    Dec ]
                  "every action slot in the fixture, in preorder"
          }

          test "map id changes nothing" {
              let mapped = TreeView.map id view
              Expect.equal (encoding mapped) (encoding view) "the tree encodes to the same bytes"
              Expect.equal (messages mapped.Tree) (messages view.Tree) "every action dispatches the same message"
              Expect.isTrue (obj.ReferenceEquals(mapped.Sources, view.Sources)) "the sources are the same value"
          }

          test "map composes" {
              let f = label
              let g (s: string) = s.Length
              let once = TreeView.map (f >> g) view
              let twice = view |> TreeView.map f |> TreeView.map g
              Expect.equal (encoding once) (encoding twice) "the two trees encode to the same bytes"
              Expect.equal (messages once.Tree) (messages twice.Tree) "and dispatch the same messages"
              Expect.isTrue (obj.ReferenceEquals(once.Sources, twice.Sources)) "from the same sources"
          }

          test "a mapped view dispatches the mapped message for every action in its tree" {
              let mapped = TreeView.map label view

              Expect.equal
                  (messages mapped.Tree)
                  (messages view.Tree |> List.map label)
                  "each action dispatches f of what it dispatched before"

              Expect.equal (encoding mapped) (encoding view) "and nothing else in the tree moves"
          }

          test "mapping does not change the sources" {
              let mapped = TreeView.map label view
              Expect.isTrue (obj.ReferenceEquals(mapped.Sources, sources)) "the very value the view was given"
              Expect.equal mapped.Sources.State sources.State "so its state reads as before"
          }

          test "a view of a tree alone reads empty sources" {
              let bare = TreeView.ofTree fixture
              Expect.isTrue (Map.isEmpty bare.Sources.State) "no state"
              Expect.isTrue (Map.isEmpty bare.Sources.QueryResults) "no query results"
              Expect.isTrue (obj.ReferenceEquals(bare.Tree, fixture)) "and the tree it was given"
          } ]
