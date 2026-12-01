module FableRender.GridTransferMountTests

// ============================================================================
//  Phase 2918 — the transfer landing control on a mounted tree.
//
//  The decisions are pure and pinned on .NET (`GridTransfer.placeShown`,
//  `GridTransfer.handleShortcuts`); what only a mounted tree can show is that
//  the renderer WIRES them: the control's `hidden` attribute at the first
//  render, after a Control+X lift, after Escape and after a drag ends, and the
//  handle's `aria-keyshortcuts`. Every case mounts its own board and leaves
//  nothing in flight.
//
//  The board: `todo` releases to `board`; `done` and `empty` accept from
//  `board`; `archive` accepts from `other`, so a lift from `todo` is on another
//  channel for it. `empty` holds no rows.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open FableRender.Dom
open FableRender.Expecto

type private Msg = NoOp

let private node (id: string) (kind: NodeKind<Msg>) : Node<Msg> =
    { Id = id
      Kind = kind
      State = None
      Style = None
      Accessibility = None
      Motion = Defaults.Motion.none
      Fallback = None
      ExtraAttributes = None
      KeptMembers = Fuaran.UI.HostPrelude.KeptMembers.empty
      Tooltip = None
      Visible = None }

let private row (id: string) : Map<string, obj> =
    Map.ofList [ "id", box id; "title", box ("Task " + id) ]

let private grid (id: string) (outKey: string option) (inKey: string option) (ids: string list) : Node<Msg> =
    node
        id
        (NodeKind.DataGrid(
            { Defaults.dataGrid with
                Source = Binding.Static(Some(Seq.ofList (List.map row ids)))
                RowKeyField = Some "id"
                TransferOutKey = outKey
                TransferInKey = inKey
                Columns =
                    [ { Defaults.columnErased with
                          Label = "Title"
                          Field = Some "title" } ] }
        ))

let private board () : Node<Msg> =
    node
        "board"
        (NodeKind.Box(
            { Defaults.box with
                Children =
                    [ grid "todo" (Some "board") None [ "t-1"; "t-2" ]
                      grid "done" None (Some "board") [ "t-3" ]
                      grid "archive" None (Some "other") [ "t-4" ]
                      grid "empty" None (Some "board") [] ] }
        ))

[<Emit("$0.dispatchEvent(new KeyboardEvent('keydown', { key: $1, ctrlKey: $2, bubbles: true, cancelable: true }))")>]
let private keyDown (target: obj) (key: string) (ctrl: bool) : unit = jsNative

[<Emit("$0.dispatchEvent(new ($0.ownerDocument.defaultView.Event)($1, { bubbles: true, cancelable: true }))")>]
let private fire (target: obj) (eventName: string) : unit = jsNative

[<Emit("$0.hasAttribute('hidden')")>]
let private isHidden (el: obj) : bool = jsNative

[<Emit("$0.getAttribute($1)")>]
let private attr (el: obj) (name: string) : string = jsNative

type private Board() =
    let container = newContainer ()
    let root = createRoot container

    do flushSync (fun () -> rootRender root (Render.renderWithSources BindingResolver.empty ignore (board ())))

    member _.Place(gridId: string) : obj =
        let el = Browser.Dom.document.getElementById (gridId + "-fuaran-drag-place")

        if isNull (box el) then
            failtest ("no landing control for " + gridId)
        else
            box el

    member _.Status(gridId: string) : string =
        (Browser.Dom.document.getElementById (gridId + "-fuaran-drag-status")).textContent

    /// The first row's handle in `todo`, found from its live region's parent:
    /// the transfer wrapper holds the grid, the control and the region.
    member _.TodoHandle: obj =
        let wrapper =
            (Browser.Dom.document.getElementById "todo-fuaran-drag-status").parentElement

        box (wrapper.querySelector ".fuaran-grid-reorder-handle")

    member _.Close() : unit =
        flushSync (fun () -> rootUnmount root)
        removeContainer container

let private withBoard (body: Board -> unit) : unit =
    let b = Board()

    try
        body b
    finally
        b.Close()

let tests =
    testList
        "Phase 2918 — the landing control appears when it can act"
        [ testCase "nothing in flight: a non-empty receiving list shows no control, an empty one does"
          <| fun () ->
              withBoard (fun b ->
                  Expect.isTrue (isHidden (b.Place "done")) "done holds a row and nothing is in flight"
                  Expect.isTrue (isHidden (b.Place "archive")) "archive likewise"
                  Expect.isFalse (isHidden (b.Place "empty")) "an empty list keeps its landing area")

          testCase "the control says what it does, in its text and its name"
          <| fun () ->
              withBoard (fun b ->
                  let place = b.Place "empty"

                  Expect.equal
                      (unbox<Browser.Types.HTMLElement> place).textContent
                      GridTransfer.placeLabel
                      "the visible text"

                  Expect.equal (attr place "aria-label") GridTransfer.placeAccessibleName "the accessible name")

          testCase "a Control+X lift shows each receiving list's control, and only those"
          <| fun () ->
              withBoard (fun b ->
                  keyDown b.TodoHandle "x" true

                  Expect.isFalse (isHidden (b.Place "done")) "done can receive the lifted row"
                  Expect.isFalse (isHidden (b.Place "empty")) "empty can too"

                  Expect.isTrue
                      (isHidden (b.Place "archive"))
                      "archive is on another channel: adjacency grants nothing"

                  Expect.isTrue
                      ((b.Status "todo").Contains GridTransfer.placeLabel)
                      ("the lift says where to go, in: " + b.Status "todo")

                  keyDown b.TodoHandle "Escape" false
                  Expect.isTrue (isHidden (b.Place "done")) "Escape puts the row down and the control away"
                  Expect.isFalse (isHidden (b.Place "empty")) "the empty list keeps its area")

          testCase "dragend clears what is in flight and hides the control"
          <| fun () ->
              withBoard (fun b ->
                  keyDown b.TodoHandle "x" true
                  Expect.isFalse (isHidden (b.Place "done")) "shown while the row is in flight"
                  fire b.TodoHandle "dragend"
                  Expect.isTrue (isHidden (b.Place "done")) "hidden once nothing is in flight")

          testCase "a releasing grid that cannot reorder advertises the chord alone"
          <| fun () ->
              withBoard (fun b ->
                  Expect.equal (attr b.TodoHandle "aria-keyshortcuts") "Control+X" "no arrow keys that do nothing") ]
#endif
