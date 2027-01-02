/// The sketch-pad child (Phase 3178): a draft line and the lines kept so far. The draft is held in the child's MODEL
/// (the field's change handler dispatches it), not in the renderer's store, so it survives a visit to another child:
/// a control's stored value lives under the child's scope, which names its incarnation, and a model outlives a redraw
/// from any scope. Its body is reached only through the dynamic import in `Shell.fs`.
module MvuChildren.Sketch

open Fuaran.MVU
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.MVU

type Model = { Draft: string; Lines: string list }

type Msg =
    | Draft of string
    | Keep
    | Wipe

let private update (msg: Msg) (model: Model) : Model * Step<Msg, NoEffect> list =
    match msg with
    | Draft text -> { model with Draft = text }, []
    | Keep when model.Draft.Trim() = "" -> model, []
    | Keep ->
        { Draft = ""
          Lines = model.Lines @ [ model.Draft ] },
        []
    | Wipe -> { Draft = ""; Lines = [] }, []

/// The state key the draft field binds. Its value is given through the child's own sources, read from the model.
[<Literal>]
let private DraftKey = "sketch-draft"

let private view (model: Model) : TreeView<Msg> =
    let sources =
        { BindingResolver.empty with
            State = Map.ofList [ DraftKey, box model.Draft ] }

    let lines =
        match model.Lines with
        | [] -> Fuaran.text "sketch-empty" "Nothing kept on the pad yet."
        | lines -> Fuaran.list "sketch-lines" lines

    Fuaran.stack
        "sketch"
        { Defaults.stack with
            Children =
                [ Fuaran.heading
                      "sketch-title"
                      { Defaults.heading with
                          Level = 2
                          Text = TextSource.Literal "The sketch pad child" }
                  Fuaran.form
                      "sketch-form"
                      { Defaults.form with
                          Fields =
                              [ { Defaults.formField with
                                    Id = DraftKey
                                    Label = TextSource.Literal "A line for the pad"
                                    Kind =
                                        FormFieldKind.Text(
                                            Some(FieldValue.ofText (Binding.State(DraftKey, Some ""))),
                                            Some(FieldChange.ofText (fun text -> Action.dispatch (Draft text)))
                                        ) } ] }
                  Fuaran.button
                      "sketch-keep"
                      { Defaults.button with
                          Label = TextSource.Literal "Keep the line on the pad"
                          OnClick = Some(Action.dispatch Keep) }
                  Fuaran.button
                      "sketch-wipe"
                      { Defaults.button with
                          Label = TextSource.Literal "Wipe the pad"
                          OnClick = Some(Action.dispatch Wipe) }
                  lines ] }
    |> TreeView.create sources

let private sketch: Component<unit, Model, Msg, NoEffect, NoResource, TreeView<Msg>> =
    Component.plain (fun () -> { Draft = ""; Lines = [] }, []) update (fun _ -> Map.empty) view

/// The body the shell's loader links under the id `sketch`, erased here where `Msg` is concrete.
let body: ChildBody<unit, TreeView<obj>> =
    ChildBody.erasePlain sketch |> ChildBody.mapView (TreeView.map box)
