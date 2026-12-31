module Fuaran.UI.ServerDriven.Tests.LoweringTests

// ─── Phase 152 Track B: TreeOp → DomPatch lowering ──────────────
//
// The lowering joins the Track-A diff to the Track-B wire. A stub
// `renderFragment` (id → "<f id='…'/>") stands in for the host's
// Renderer.Server-backed renderer, so these assert the op→patch mapping
// without a real HTML renderer; the diff→lower pipeline test ties the
// two tracks end to end.

open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.OpStream.Replay
open Fuaran.UI.ServerDriven

/// Stub renderer — emits a marker carrying the node id so tests can assert
/// "the right node was rendered" without a real HTML renderer.
let private stubRender (n: Node<obj>) : string =
    let s = n.Id
    $"<f id='{s}'/>"

let private dash (children: Node<obj> list) : Node<obj> =
    Fuaran.dashboard
        "dash"
        { Defaults.dashboard<obj> with
            Children = children }

let private tree = dash [ Fuaran.markdown "m" "hello"; Fuaran.markdown "n" "world" ]

[<Tests>]
let tests =
    testList
        "Lowering (TreeOp → DomPatch)"
        [ test "structural ops lower directly (no render)" {
              Expect.equal
                  (Lowering.lower stubRender tree [ TreeOp.RemoveNode(NodeId "m") ])
                  [ DomPatch.RemoveNode "m" ]
                  "RemoveNode"

              Expect.equal
                  (Lowering.lower stubRender tree [ TreeOp.ReorderChildren(NodeId "dash", [ NodeId "n"; NodeId "m" ]) ])
                  [ DomPatch.ReorderChildren("dash", [ "n"; "m" ]) ]
                  "ReorderChildren maps node ids to raw strings"

              // `newTree` must be the POST-apply tree: the DOM index is now derived
              // from where the node actually landed, not carried on the op.
              let afterMove =
                  dash
                      [ Fuaran.markdown "n" "world"
                        Fuaran.dashboard
                            "other"
                            { Defaults.dashboard<obj> with
                                Children = [ Fuaran.markdown "x" "x"; Fuaran.markdown "m" "hello" ] } ]

              Expect.equal
                  (Lowering.lower stubRender afterMove [ TreeOp.MoveNode(NodeId "m", NodeId "other") ])
                  [ DomPatch.MoveNode("m", "other", 1) ]
                  "MoveNode → identity-preserving DomPatch.MoveNode, index derived from the result"
          }

          test "InsertChild renders the inserted subtree into an InsertFragment" {
              let child = Fuaran.markdown "fresh" "new"

              // Post-apply tree: the child appended, so it is last (index 2).
              let afterInsert =
                  dash [ Fuaran.markdown "m" "hello"; Fuaran.markdown "n" "world"; child ]

              Expect.equal
                  (Lowering.lower stubRender afterInsert [ TreeOp.InsertChild(NodeId "dash", child) ])
                  [ DomPatch.InsertFragment("dash", 2, "<f id='fresh'/>") ]
                  "InsertChild → InsertFragment, index derived from the result"
          }

          test "content ops re-render the changed node into a ReplaceFragment" {
              // A content op the prop map does not cover looks the node up in the
              // new tree and re-renders it; Markdown's text is rendered markup.
              let updated = dash [ Fuaran.markdown "m" "CHANGED"; Fuaran.markdown "n" "world" ]

              Expect.equal
                  (Lowering.lower
                      stubRender
                      updated
                      [ TreeOp.UpdateProp(
                            NodeId "m",
                            "Text",
                            PropValue.Native(Unchecked.nonNull (box (TextSource.Literal "CHANGED")))
                        ) ])
                  [ DomPatch.ReplaceFragment("m", "<f id='m'/>") ]
                  "UpdateProp → ReplaceFragment of the changed node (rendered from the new tree)"
          }

          test "a content op whose node is absent from the new tree yields nothing" {
              Expect.equal
                  (Lowering.lower stubRender tree [ TreeOp.UpdateStyle(NodeId "ghost", Defaults.style) ])
                  []
                  "no node, no patch"
          }

          test "Batch flattens to the concatenated lowering of its inner ops" {
              let ops =
                  [ TreeOp.Batch [ TreeOp.RemoveNode(NodeId "m"); TreeOp.MoveNode(NodeId "n", NodeId "dash") ] ]

              // Post-apply: `m` is gone and `n` was re-appended, so dash holds [n]
              // and the derived DOM index is 0.
              let afterBatch = dash [ Fuaran.markdown "n" "world" ]

              Expect.equal
                  (Lowering.lower stubRender afterBatch ops)
                  [ DomPatch.RemoveNode "m"; DomPatch.MoveNode("n", "dash", 0) ]
                  "Batch is flattened in order"
          }

          test "end-to-end: diff → lower produces a targeted patch for a leaf text change" {
              let a = dash [ Fuaran.markdown "m" "before" ]
              let b = dash [ Fuaran.markdown "m" "after" ]

              let patches = TreeOpDiff.diff a b |> Lowering.lower stubRender b

              // The diff localises to the changed leaf (UpdateProp Text); the
              // lowering re-renders just that node.
              Expect.equal
                  patches
                  [ DomPatch.ReplaceFragment("m", "<f id='m'/>") ]
                  "one targeted ReplaceFragment for the changed leaf"
          } ]

// ─── Phase 2526: the frame-cost reading ─────────────────────────────────────
//
// `docs/SERVER-DRIVEN-FRAME-COST.md` quotes these figures. They are UTF-8 bytes
// of the SSE frame a session pushes, through the real server renderer, so the
// reading is deterministic and the assertions below hold it to the doc.

let private serverRender (n: Node<obj>) : string =
    Fuaran.UI.Renderer.Server.Render.render Fuaran.UI.Renderer.BindingResolver.empty n

/// The values a write moves on one site.
type private SiteWrite =
    { Panel: string
      Label: string
      Cell: string
      Style: SemanticStyle option }

let private untouched (i: int) : SiteWrite =
    { Panel = $"Panel {i}"
      Label = $"Site {i}"
      Cell = "12.5"
      Style = None }

let private gridRows = 50

/// One generated site: a card holding a label, a chart and a grid.
let private siteOf (i: int) (w: SiteWrite) : Node<obj> =
    let points: Row list =
        [ for p in 1..12 -> Map.ofList [ "x", nonNull (box $"p{p}"); "y", nonNull (box (float (p * (i + 1)))) ] ]

    let site =
        Fuaran.card
            $"site-{i}"
            { Defaults.card<obj> with
                Heading = Some(TextSource.Literal w.Panel)
                Children =
                    [ Fuaran.heading
                          $"site-{i}-label"
                          { Defaults.heading with
                              Text = TextSource.Literal w.Label }
                      Fuaran.chart
                          $"site-{i}-chart"
                          { Defaults.chart<obj> with
                              Kind = ChartKind.Bar
                              Source = Binding.Static(Some(points :> Row seq))
                              XField = "x"
                              YFields = [ "y" ] }
                      Fuaran.table
                          $"site-{i}-rows"
                          { Defaults.table<obj> with
                              Headers = [ "Region"; "Genre"; "Month"; "n" ] |> List.map TextSource.Literal
                              Rows =
                                  [ for r in 1..gridRows ->
                                        [ "north"; "drama"; $"m{r}"; (if r = 7 then w.Cell else string r) ]
                                        |> List.map TextSource.Literal ] } ] }

    { site with Style = w.Style }

/// The 24-site tree, with `write` applied to site 7.
let private boardWith (write: SiteWrite -> SiteWrite) : Node<obj> =
    dash [ for i in 0..23 -> siteOf i (if i = 7 then write (untouched i) else untouched i) ]

let private frameBytes (patches: DomPatch list) : int =
    { Seq = 1
      Patches = patches
      Effects = [] }
    |> FrameWire.encodeSse
    |> System.Text.Encoding.UTF8.GetByteCount

/// The Phase 152 floor for one op: the changed node, re-rendered (or removed one by one).
let private floorOf (after: Node<obj>) (op: TreeOp<obj>) : DomPatch list =
    match op with
    | TreeOp.RemoveNode(NodeId id) -> [ DomPatch.RemoveNode id ]
    | TreeOp.UpdateProp(NodeId id, _, _)
    | TreeOp.EditNode(NodeId id, _)
    | TreeOp.UpdateState(NodeId id, _)
    | TreeOp.UpdateStyle(NodeId id, _)
    | TreeOp.PatchStyle(NodeId id, _) ->
        match Fuaran.UI.Ops.Introspect.findNode (NodeId id) after with
        | Some node -> [ DomPatch.ReplaceFragment(id, serverRender node) ]
        | None -> failtestf "the reading's op names no node: %s" id
    | other -> failtestf "the reading drew an op it does not price: %A" other

type private FrameReading =
    { Lowered: DomPatch list
      FloorBytes: int
      LoweredBytes: int }

let private readWrite (name: string) (write: SiteWrite -> SiteWrite) : FrameReading =
    let before = boardWith id
    let after = boardWith write
    let ops = TreeOpDiff.diff before after
    let floor = ops |> List.collect (floorOf after)
    let lowered = Lowering.lowerScript serverRender before ops

    let reading =
        { Lowered = lowered
          FloorBytes = frameBytes floor
          LoweredBytes = frameBytes lowered }

    printfn
        "Phase 2526 frame cost - %s: %d op(s); floor %d patch(es) %d bytes; lowered %d patch(es) [%s] %d bytes"
        name
        ops.Length
        floor.Length
        reading.FloorBytes
        lowered.Length
        (lowered |> List.map DomPatch.kind |> String.concat ",")
        reading.LoweredBytes

    reading

[<Tests>]
let frameCostTests =
    testList
        "Phase 2526 - the frame-cost reading"
        [ test "bytes and patches per write on the generated 24-site tree" {
              printfn
                  "Phase 2526 frame cost - first paint: %d bytes; empty frame: %d bytes"
                  (System.Text.Encoding.UTF8.GetByteCount(serverRender (boardWith id)))
                  (frameBytes [])

              let label = readWrite "label" (fun w -> { w with Label = "Site seven, renamed" })

              Expect.equal
                  label.Lowered
                  [ DomPatch.SetText("site-7-label", "Site seven, renamed") ]
                  "a label change arrives as one SetText"

              Expect.isLessThan label.LoweredBytes label.FloorBytes "and costs less than the fragment it replaces"

              let style =
                  readWrite "style" (fun w ->
                      { w with
                          Style =
                              Some
                                  { Defaults.style with
                                      Direction = TextDirection.Rtl } })

              Expect.isNonEmpty style.Lowered "style edit emits wrapper patches"

              Expect.isTrue
                  (style.Lowered |> List.forall (fun p -> DomPatch.kind p = "SetWrapperAttr"))
                  "a wrapper style change lowers to SetWrapperAttr without re-rendering the subtree"

              Expect.isLessThan style.LoweredBytes 500 "style edit frame drops under 500 bytes (Phase 3063)"
              Expect.isLessThan style.LoweredBytes style.FloorBytes "and costs far less than the 22 KB fragment floor"

              let row = readWrite "row" (fun w -> { w with Cell = "99.5" })

              Expect.equal
                  (row.Lowered |> List.map DomPatch.kind)
                  [ "ReplaceFragment" ]
                  "a row change is one re-render, not the diff's two"

              Expect.isLessThan row.LoweredBytes row.FloorBytes "which is what the frame stops paying for"

              let panel = readWrite "card heading" (fun w -> { w with Panel = "Renamed panel" })

              Expect.equal
                  panel.Lowered
                  [ DomPatch.SetSlotText("site-7", "heading", "Renamed panel") ]
                  "a headed container's heading change lowers to one SetSlotText"

              Expect.isLessThan panel.LoweredBytes 500 "card heading edit frame drops under 500 bytes (Phase 3063)"
              Expect.isLessThan panel.LoweredBytes panel.FloorBytes "and costs far less than the 22 KB fragment floor"

              // Range removal reading on the 24-site dashboard: drop 12 contiguous site cards (4..15)
              // and clear all 24 site cards (0..23), comparing RemoveRange against per-node RemoveNode.
              let beforeBoard = boardWith id

              let afterDrop12 =
                  dash
                      [ for i in 0..23 do
                            if i < 4 || i > 15 then
                                yield siteOf i (untouched i) ]

              let opsDrop12 = TreeOpDiff.diff beforeBoard afterDrop12
              let floorDrop12 = opsDrop12 |> List.collect (floorOf afterDrop12)
              let loweredDrop12 = Lowering.lowerScript serverRender beforeBoard opsDrop12
              let floorDrop12Bytes = frameBytes floorDrop12
              let loweredDrop12Bytes = frameBytes loweredDrop12

              printfn
                  "Phase 3063 frame cost - remove 12 sites: %d op(s); floor %d patch(es) %d bytes; lowered %d patch(es) [%s] %d bytes"
                  opsDrop12.Length
                  floorDrop12.Length
                  floorDrop12Bytes
                  loweredDrop12.Length
                  (loweredDrop12 |> List.map DomPatch.kind |> String.concat ",")
                  loweredDrop12Bytes

              Expect.equal
                  loweredDrop12
                  [ DomPatch.RemoveRange("dash", 4, 12) ]
                  "12 contiguous site removals coalesce to one RemoveRange"

              Expect.isLessThan loweredDrop12Bytes 500 "RemoveRange frame is under 500 bytes"
              Expect.isLessThan loweredDrop12Bytes floorDrop12Bytes "and smaller than 12 individual RemoveNode patches"

              let afterClear24 = dash []
              let opsClear24 = TreeOpDiff.diff beforeBoard afterClear24
              let floorClear24 = opsClear24 |> List.collect (floorOf afterClear24)
              let loweredClear24 = Lowering.lowerScript serverRender beforeBoard opsClear24
              let floorClear24Bytes = frameBytes floorClear24
              let loweredClear24Bytes = frameBytes loweredClear24

              printfn
                  "Phase 3063 frame cost - clear 24 sites: %d op(s); floor %d patch(es) %d bytes; lowered %d patch(es) [%s] %d bytes"
                  opsClear24.Length
                  floorClear24.Length
                  floorClear24Bytes
                  loweredClear24.Length
                  (loweredClear24 |> List.map DomPatch.kind |> String.concat ",")
                  loweredClear24Bytes

              Expect.equal
                  loweredClear24
                  [ DomPatch.RemoveRange("dash", 0, 24) ]
                  "clearing all 24 sites coalesces to one RemoveRange"

              Expect.isLessThan
                  loweredClear24Bytes
                  floorClear24Bytes
                  "and shrinks the clear frame over 24 RemoveNode patches"
          } ]

// ─── Phase 2526: the prop map and the DOM-equivalence law ───────────────────
//
// The law: for generated trees and op scripts, applying the lowered patches to
// the old tree's DOM yields the DOM of the new tree, as the real server renderer
// writes both. `Dom` models the shim's applier; the shim itself runs the same
// patch kinds in the content-js harness.

module private Dom =
    type Element =
        | Element of tag: string * attrs: Map<string, string> * children: Element list
        | Text of string

    let private decode (s: string) : string =
        nonNull (System.Net.WebUtility.HtmlDecode s)

    /// The renderer's own output, which is all this has to read: every element
    /// closed or void, every attribute value double-quoted.
    let parse (html: string) : Element list =
        let mutable i = 0

        let until (c: char) =
            let start = i

            while html[i] <> c do
                i <- i + 1

            html.Substring(start, i - start)

        let attribute () =
            let start = i

            while html[i] <> '=' && html[i] <> ' ' && html[i] <> '>' && html[i] <> '/' do
                i <- i + 1

            let name = html.Substring(start, i - start)

            if html[i] = '=' then
                i <- i + 2
                let value = until '"'
                i <- i + 1
                name, decode value
            else
                name, ""

        let rec children () : Element list =
            if i >= html.Length then
                []
            elif html[i] = '<' && html[i + 1] = '/' then
                until '>' |> ignore
                i <- i + 1
                []
            elif html[i] = '<' then
                i <- i + 1
                let start = i

                while html[i] <> ' ' && html[i] <> '>' && html[i] <> '/' do
                    i <- i + 1

                let tag = html.Substring(start, i - start)
                let mutable attrs = Map.empty

                while html[i] <> '>' && html[i] <> '/' do
                    if html[i] = ' ' then
                        i <- i + 1
                    else
                        attrs <- attrs.Add(attribute ())

                if html[i] = '/' then
                    i <- i + 1

                i <- i + 1

                let kids =
                    if Fuaran.UI.Renderer.ElementPlan.voidTags.Contains tag then
                        []
                    else
                        children ()

                Element(tag, attrs, kids) :: children ()
            else
                let start = i

                while i < html.Length && html[i] <> '<' do
                    i <- i + 1

                Text(decode (html.Substring(start, i - start))) :: children ()

        children ()

    /// Where the applier lands a granular patch: `true` is the shim's `bodyOf`.
    let private onBody (toBody: bool) (f: Element -> Element) (wrapper: Element) : Element =
        match wrapper with
        | Element(tag, attrs, children) when toBody ->
            let index =
                children
                |> List.findIndex (function
                    | Element _ -> true
                    | Text _ -> false)

            Element(tag, attrs, children |> List.mapi (fun i c -> if i = index then f c else c))
        | other -> f other

    let rec private rewrite (id: string) (f: Element -> Element list) (el: Element) : Element list =
        match el with
        | Element(_, attrs, _) when attrs.TryFind "data-fuaran-node-id" = Some id -> f el
        | Element(tag, attrs, children) -> [ Element(tag, attrs, children |> List.collect (rewrite id f)) ]
        | Text _ -> [ el ]

    /// Direct Fuaran-node children of `wrapper` (descendants carrying `data-fuaran-node-id`
    /// whose nearest marked ancestor is `wrapper`), in document order.
    let private directMarkedChildIds (wrapper: Element) : string list =
        let rec collectInside (el: Element) : string list =
            match el with
            | Text _ -> []
            | Element(_, attrs, kids) ->
                match attrs.TryFind "data-fuaran-node-id" with
                | Some cid -> [ cid ]
                | None -> kids |> List.collect collectInside

        match wrapper with
        | Element(_, _, kids) -> kids |> List.collect collectInside
        | Text _ -> []

    /// One patch, by the shim's `applyPatch`.
    let apply (toBody: bool) (dom: Element list) (patch: DomPatch) : Element list =
        let onNode id f =
            dom |> List.collect (rewrite id (fun el -> [ onBody toBody f el ]))

        let onWrapper id f =
            dom |> List.collect (rewrite id (fun el -> [ f el ]))

        let withAttrs (edit: Map<string, string> -> Map<string, string>) (el: Element) =
            match el with
            | Element(tag, attrs, children) -> Element(tag, edit attrs, children)
            | Text _ -> failtest "an attribute patch reached a text node"

        match patch with
        | DomPatch.SetAttr(id, name, value) -> onNode id (withAttrs (Map.add name value))
        | DomPatch.RemoveAttr(id, name) -> onNode id (withAttrs (Map.remove name))
        | DomPatch.SetWrapperAttr(id, name, value) -> onWrapper id (withAttrs (Map.add name value))
        | DomPatch.RemoveWrapperAttr(id, name) -> onWrapper id (withAttrs (Map.remove name))
        | DomPatch.SetText(id, text) ->
            onNode id (fun el ->
                match el with
                | Element(tag, attrs, _) -> Element(tag, attrs, (if text = "" then [] else [ Text text ]))
                | Text _ -> failtest "a text patch reached a text node")
        | DomPatch.AppendText(id, delta) ->
            onNode id (fun el ->
                match el with
                | Element(tag, attrs, children) ->
                    let next =
                        if delta = "" then
                            children
                        else
                            match List.rev children with
                            | Text existing :: rest -> List.rev (Text(existing + delta) :: rest)
                            | _ -> children @ [ Text delta ]

                    Element(tag, attrs, next)
                | Text _ -> failtest "an append-text patch reached a text node")
        | DomPatch.SetSlotText(id, slot, text) ->
            if slot <> "heading" then
                dom
            else
                onNode id (fun el ->
                    match el with
                    | Element(tag, attrs, children) ->
                        let firstElIdx =
                            children
                            |> List.tryFindIndex (function
                                | Element _ -> true
                                | Text _ -> false)

                        match firstElIdx with
                        | Some idx ->
                            let updated =
                                children
                                |> List.mapi (fun i c ->
                                    if i <> idx then
                                        c
                                    else
                                        match c with
                                        | Element(htag, hattrs, _) when
                                            not (hattrs.ContainsKey "data-fuaran-node-id")
                                            && (htag = "header" || htag = "summary")
                                            ->
                                            Element(htag, hattrs, (if text = "" then [] else [ Text text ]))
                                        | unchanged -> unchanged)

                            Element(tag, attrs, updated)
                        | None -> el
                    | Text _ -> failtest "a slot-text patch reached a text node")
        | DomPatch.ReplaceFragment(id, html) -> dom |> List.collect (rewrite id (fun _ -> parse html))
        | DomPatch.RemoveNode id -> dom |> List.collect (rewrite id (fun _ -> []))
        | DomPatch.RemoveRange(parentId, start, count) ->
            if count <= 0 || start < 0 then
                dom
            else
                onWrapper parentId (fun parent ->
                    let kidIds = directMarkedChildIds parent

                    if start >= kidIds.Length then
                        parent
                    else
                        let stop = min kidIds.Length (start + count)
                        let doomed = kidIds[start .. stop - 1] |> Set.ofList

                        let rec dropDoomed (el: Element) : Element list =
                            match el with
                            | Element(_, attrs, _) when
                                (match attrs.TryFind "data-fuaran-node-id" with
                                 | Some cid -> doomed.Contains cid
                                 | None -> false)
                                ->
                                []
                            | Element(t, a, cs) -> [ Element(t, a, cs |> List.collect dropDoomed) ]
                            | Text _ -> [ el ]

                        match parent with
                        | Element(t, a, cs) -> Element(t, a, cs |> List.collect dropDoomed)
                        | Text _ -> parent)
        | other -> failtestf "the law drew a patch the applier does not model: %A" other

type private Rng = { mutable State: uint64 }

let private rngOf (seed: int) : Rng =
    { State = uint64 seed * 6364136223846793005UL + 1442695040888963407UL }

let private below (bound: int) (r: Rng) : int =
    r.State <- r.State * 6364136223846793005UL + 1442695040888963407UL
    int ((r.State >>> 33) % uint64 bound)

let private pick (values: 'a list) (r: Rng) : 'a = values[below values.Length r]

let private native (v: 'a) : PropValue = PropValue.Native(nonNull (box v))

let private texts =
    [ "plain"
      "with <angle> & ampersand"
      "\"quoted\" 'text'"
      "  spaced  "
      "ünï çødé"
      "" ]

let private text (r: Rng) : PropValue = PropValue.Wire(JStr(pick texts r))

/// A cleared option: the wire has no null, so a clear is the typed `None`.
let private cleared: PropValue = PropValue.Native(Unchecked.defaultof<obj>)

let private optional (values: string list) (r: Rng) : PropValue =
    match below 3 r with
    | 0 -> cleared
    | _ -> PropValue.Wire(JStr(pick values r))

let private boundText: TextSource = TextSource.I18n("a.key", Map.empty)

/// A mapped or unmapped leaf, with a tooltip on some of them so a hint sits behind the body.
let private leafOf (id: string) (r: Rng) : Node<obj> =
    let label = TextSource.Literal(pick texts r)

    let node: Node<obj> =
        match below 9 r with
        | 0 ->
            Fuaran.heading
                id
                { Defaults.heading with
                    Text = label
                    Level = 1 + below 6 r }
        | 1 -> Fuaran.badge id { Defaults.badge with Label = label }
        | 2 ->
            Fuaran.button
                id
                { Defaults.button<obj> with
                    Label = label }
        | 3 ->
            Fuaran.button
                id
                { Defaults.button<obj> with
                    Label = label
                    Icon = Some "star" }
        | 4 -> Fuaran.iconSpec id { Defaults.icon with Icon = "star" }
        | 5 ->
            Fuaran.linkSpec
                id
                { Defaults.link with
                    Href = Binding.Static(Some "https://example.test/a")
                    Label = label
                    Rel = Some "nofollow"
                    Target = Some "_blank" }
        | 6 -> Fuaran.textSpec id { Text = label }
        | 7 ->
            Fuaran.callout
                id
                { Defaults.callout<obj> with
                    Body = TextSource.Literal "notice" }
        | _ -> Fuaran.markdown id "a *body*"

    let withHint =
        if below 3 r = 0 then
            { node with
                Tooltip = Some(TextSource.Literal "a hint") }
        else
            node

    if below 4 r = 0 then
        { withHint with
            Style =
                Some
                    { Defaults.style with
                        Direction = TextDirection.Rtl } }
    else
        withHint

/// A headed or unheaded container holding generated leaves, exercising `SetSlotText`,
/// wrapper `SetWrapperAttr` / `RemoveWrapperAttr`, and `RemoveRange`.
let private containerOf (id: string) (r: Rng) : Node<obj> =
    let kids = [ for j in 1 .. 3 + below 3 r -> leafOf $"{id}-c{j}" r ]

    let optHeading =
        if below 3 r = 0 then
            None
        else
            Some(TextSource.Literal(pick texts r))

    let node: Node<obj> =
        match below 3 r with
        | 0 ->
            Fuaran.card
                id
                { Defaults.card<obj> with
                    Heading = optHeading
                    Children = kids }
        | 1 ->
            Fuaran.summaryList
                id
                { Heading = optHeading
                  Children = kids }
        | _ ->
            Fuaran.disclosure
                id
                { Defaults.disclosure<obj> with
                    Heading = TextSource.Literal(pick texts r)
                    DefaultOpen = below 2 r = 0
                    Children = kids }

    let withHint =
        if below 4 r = 0 then
            { node with
                Tooltip = Some(TextSource.Literal "section hint") }
        else
            node

    if below 3 r = 0 then
        { withHint with
            Style =
                Some
                    { (withHint.Style |> Option.defaultValue Defaults.style) with
                        Direction = TextDirection.Rtl } }
    else
        withHint

let private randomStyleOp (id: NodeId) (r: Rng) : TreeOp<obj> =
    let tone =
        pick
            [ ToneVariant.Default
              ToneVariant.Brand
              ToneVariant.Success
              ToneVariant.Warning
              ToneVariant.Critical ]
            r

    let direction = pick [ TextDirection.Auto; TextDirection.Ltr; TextDirection.Rtl ] r
    let emphasis = pick [ Emphasis.Normal; Emphasis.Loud ] r

    let weight =
        pick [ StyleWeight.Compact; StyleWeight.Standard; StyleWeight.Spacious ] r

    let role = pick [ StyleRole.None; StyleRole.Eyebrow; StyleRole.Lede ] r

    let appearance =
        pick [ Appearance.Auto; Appearance.Solid; Appearance.Outline; Appearance.Plain ] r

    if below 2 r = 0 then
        TreeOp.UpdateStyle(
            id,
            { Defaults.style with
                Tone = tone
                Direction = direction
                Emphasis = emphasis
                Weight = weight
                Role = role
                Appearance = appearance }
        )
    else
        TreeOp.PatchStyle(
            id,
            { StyleDelta.empty with
                Tone = if below 2 r = 0 then Some tone else None
                Direction = Some direction
                Emphasis = if below 2 r = 0 then Some emphasis else None
                Weight = if below 2 r = 0 then Some weight else None
                Role = if below 3 r = 0 then Some role else None
                Appearance = if below 3 r = 0 then Some appearance else None }
        )

/// One drawn op batch (1 op for content/style edits, 1..3 ops for child removals)
/// against a live `node` in the current tree.
let private opsFor (node: Node<obj>) (r: Rng) : TreeOp<obj> list =
    let id = NodeId node.Id
    let prop field value = [ TreeOp.UpdateProp(id, field, value) ]

    if below 5 r = 0 then
        [ randomStyleOp id r ]
    else
        match node.Kind with
        | NodeKind.Box { Children = kids }
        | NodeKind.SummaryList { Children = kids } ->
            match below 5 r with
            | 0 when kids.Length >= 2 ->
                let count = min kids.Length (2 + below 2 r)
                let start = below (kids.Length - count + 1) r
                let slice = kids[start .. start + count - 1]
                let ordered = if below 2 r = 0 then slice else List.rev slice
                [ for c in ordered -> TreeOp.RemoveNode(NodeId c.Id) ]
            | 1 when kids.Length >= 1 ->
                let c = pick kids r
                [ TreeOp.RemoveNode(NodeId c.Id) ]
            | 2 -> prop "Heading" cleared
            | 3 -> prop "Heading" (native (Some boundText))
            | _ -> prop "Heading" (text r)
        | NodeKind.Disclosure { Children = kids } ->
            match below 4 r with
            | 0 when kids.Length >= 2 ->
                let count = min kids.Length (2 + below 2 r)
                let start = below (kids.Length - count + 1) r
                let slice = kids[start .. start + count - 1]
                let ordered = if below 2 r = 0 then slice else List.rev slice
                [ for c in ordered -> TreeOp.RemoveNode(NodeId c.Id) ]
            | 1 -> prop "Heading" (native boundText)
            | _ -> prop "Heading" (text r)
        | NodeKind.Heading _ ->
            match below 4 r with
            | 0 -> prop "Level" (PropValue.Wire(JInt(1 + below 6 r)))
            | 1 -> prop "Text" (native boundText)
            | 2 ->
                [ TreeOp.EditNode(
                      id,
                      NodeKind.Heading
                          { Defaults.heading with
                              Text = TextSource.Literal(pick texts r) }
                  ) ]
            | _ -> prop "Text" (text r)
        | NodeKind.Badge _ ->
            match below 2 r with
            | 0 -> [ TreeOp.UpdateState(id, Defaults.stateBehaviour<obj>) ]
            | _ -> prop "Label" (text r)
        | NodeKind.Button _ -> prop "Label" (text r)
        | NodeKind.Icon _ ->
            match below 3 r with
            | 0 -> prop "Icon" (PropValue.Wire(JStr "moon"))
            | 1 -> prop "Size" (native (pick [ IconSize.Small; IconSize.Large ] r))
            | _ -> prop "Label" (optional [ "A moon"; "<A> star" ] r)
        | NodeKind.Link _ ->
            match below 4 r with
            | 0 -> prop "Rel" (optional [ "external"; "noopener" ] r)
            | 1 -> prop "Target" (optional [ "_blank"; "_self"; "named" ] r)
            | 2 -> prop "Download" (PropValue.Wire(JBool(below 2 r = 0)))
            | _ -> prop "Label" (text r)
        | NodeKind.Text _ ->
            match below 3 r with
            | 0 -> [ TreeOp.AppendText(id, pick texts r) ]
            | 1 -> [ TreeOp.EditNode(id, NodeKind.Text { Text = TextSource.Literal(pick texts r) }) ]
            | _ -> prop "Text" (text r)
        | NodeKind.Markdown _ ->
            match below 2 r with
            | 0 -> [ TreeOp.AppendText(id, pick texts r) ]
            | _ -> prop "Text" (text r)
        | NodeKind.Callout _ -> [ randomStyleOp id r ]
        | _ -> [ randomStyleOp id r ]

let rec private liveTargets (rootId: string) (n: Node<obj>) : Node<obj> list =
    let here = if n.Id = rootId then [] else [ n ]

    let below =
        Fuaran.UI.Ops.Introspect.getChildren n.Kind
        |> Option.defaultValue []
        |> List.collect (liveTargets rootId)

    here @ below

/// One generated (tree, op script), advancing `cur` at each step so every drawn op
/// targets a live node even after earlier removals.
let private drawn (seed: int) : Node<obj> * TreeOp<obj> list =
    let r = rngOf seed
    let leaves = [ for i in 1 .. 2 + below 4 r -> leafOf $"leaf-{i}" r ]
    let containers = [ for i in 1 .. 1 + below 2 r -> containerOf $"box-{i}" r ]
    let initial = dash (leaves @ containers)
    let mutable cur = initial
    let acc = ResizeArray<TreeOp<obj>>()
    let steps = 2 + below 5 r

    for _ in 1..steps do
        let targets = liveTargets initial.Id cur

        if not targets.IsEmpty then
            for op in opsFor (pick targets r) r do
                match Fuaran.UI.Ops.Apply.apply op cur with
                | Ok next ->
                    cur <- next
                    acc.Add op
                | Error e -> failtestf "a drawn op did not apply: %A -> %A" op e

    initial, List.ofSeq acc

/// The law on one (tree, script): `None`, or the patches and the two DOMs.
let private divergenceWith
    (slotOf: NodeKind<obj> -> string -> Lowering.PropSlot option)
    (applyPatch: Dom.Element list -> DomPatch -> Dom.Element list)
    (tree: Node<obj>, ops: TreeOp<obj> list)
    : (DomPatch list * string) option =
    let after =
        ops
        |> List.fold
            (fun t op ->
                match Fuaran.UI.Ops.Apply.apply op t with
                | Ok t' -> t'
                | Error e -> failtestf "a drawn op did not apply: %A -> %A" op e)
            tree

    let patches = Lowering.lowerScriptWith slotOf serverRender tree ops

    let patched = patches |> List.fold applyPatch (Dom.parse (serverRender tree))

    let rendered = Dom.parse (serverRender after)

    if patched = rendered then
        None
    else
        Some(patches, sprintf "patched: %A\nrendered: %A" patched rendered)

let private divergence
    (slotOf: NodeKind<obj> -> string -> Lowering.PropSlot option)
    (toBody: bool)
    (pair: Node<obj> * TreeOp<obj> list)
    : (DomPatch list * string) option =
    divergenceWith slotOf (Dom.apply toBody) pair

let private lawSeeds = [ 1..400 ]

let private lawHolds (slotOf: NodeKind<obj> -> string -> Lowering.PropSlot option) (toBody: bool) : bool =
    lawSeeds
    |> List.forall (fun seed -> (divergence slotOf toBody (drawn seed)).IsNone)

let private lawHoldsWithApplier (applyPatch: Dom.Element list -> DomPatch -> Dom.Element list) : bool =
    lawSeeds
    |> List.forall (fun seed -> (divergenceWith Lowering.PropSlot.slotOf applyPatch (drawn seed)).IsNone)

/// Every mapped prop, on a node that bears it.
let private mapped: (Node<obj> * string) list =
    let heading = Fuaran.heading "x" { Defaults.heading with Level = 3 }
    let textNode = Fuaran.text "x" "hello"
    let badge = Fuaran.badge "x" Defaults.badge
    let button = Fuaran.button "x" Defaults.button<obj>
    let icon = Fuaran.iconSpec "x" { Defaults.icon with Icon = "star" }

    let link =
        Fuaran.linkSpec
            "x"
            { Defaults.link with
                Rel = Some "external"
                Target = Some "_blank"
                Download = true }

    [ heading, "Text"
      textNode, "Text"
      badge, "Label"
      button, "Label"
      icon, "Icon"
      icon, "Size"
      icon, "Label"
      link, "Label"
      link, "Rel"
      link, "Target"
      link, "Download" ]

[<Tests>]
let granularTests =
    testList
        "Phase 2526 - the granular lowering"
        [ test "every mapped prop renders to exactly that attribute, on the node's body element" {
              for node, field in mapped do
                  let context =
                      sprintf "%s.%s" (Fuaran.UI.Renderer.RenderParity.nodeKindName node.Kind) field

                  let slot =
                      match Lowering.PropSlot.slotOf node.Kind field with
                      | Some slot -> slot
                      | None -> failtestf "%s is not in the map" context

                  let attrs, children =
                      match Dom.parse (serverRender node) with
                      | [ Dom.Element(_, _, (Dom.Element(_, attrs, children) :: _)) ] -> attrs, children
                      | other -> failtestf "%s: the wrapper holds no body element: %A" context other

                  match Lowering.PropSlot.patches node slot with
                  | None -> failtestf "%s: the plan does not bear the slot out" context
                  | Some patches ->
                      for patch in patches do
                          match patch with
                          | DomPatch.SetText(_, text) ->
                              Expect.equal
                                  children
                                  (if text = "" then [] else [ Dom.Text text ])
                                  $"{context}: the text is the body's whole content"
                          | DomPatch.SetAttr(_, name, value) ->
                              Expect.equal
                                  (attrs.TryFind name)
                                  (Some value)
                                  $"{context}: the renderer wrote {name} on the body"
                          | DomPatch.RemoveAttr(_, name) ->
                              Expect.isNone (attrs.TryFind name) $"{context}: the renderer wrote no {name}"
                          | other -> failtestf "%s: the map produced %A" context other
          }

          test "a field the map does not cover keeps the floor" {
              let heading = Fuaran.heading "x" { Defaults.heading with Level = 3 }
              let markdown = Fuaran.markdown "x" "body"

              Expect.isNone (Lowering.PropSlot.slotOf heading.Kind "Level") "Level moves the tag"
              Expect.isNone (Lowering.PropSlot.slotOf markdown.Kind "Text") "Markdown's text is rendered markup"

              let protectedLink =
                  Fuaran.linkSpec
                      "x"
                      { Defaults.link with
                          Protection = Some LinkProtection.Email }

              Expect.isNone (Lowering.PropSlot.slotOf protectedLink.Kind "Label") "a protected anchor is pre-built"

              let iconButton =
                  Fuaran.button
                      "x"
                      { Defaults.button<obj> with
                          Icon = Some "star" }

              Expect.isNone
                  (Lowering.PropSlot.slotOf iconButton.Kind "Label")
                  "an icon makes the label one child of two"
          }

          test "a bound text keeps the floor: its value is the host's to resolve" {
              let node =
                  Fuaran.heading
                      "x"
                      { Defaults.heading with
                          Text = boundText }

              Expect.equal
                  (Lowering.lower serverRender node [ TreeOp.UpdateProp(NodeId "x", "Text", native boundText) ])
                  [ DomPatch.ReplaceFragment("x", serverRender node) ]
                  "no SetText carries a value this core cannot resolve"
          }

          test "applying the lowered patches to the old DOM yields the re-rendered DOM" {
              for seed in lawSeeds do
                  match divergence Lowering.PropSlot.slotOf true (drawn seed) with
                  | None -> ()
                  | Some(patches, doms) -> failtestf "seed %d: %A\n%s" seed patches doms

              // Adequacy: a generator that never reached an arm certified nothing about it.
              let kinds =
                  lawSeeds
                  |> List.collect (fun seed ->
                      let tree, ops = drawn seed
                      Lowering.lowerScript serverRender tree ops |> List.map DomPatch.kind)
                  |> Set.ofList

              Expect.equal
                  kinds
                  (set
                      [ "SetText"
                        "AppendText"
                        "SetSlotText"
                        "SetAttr"
                        "RemoveAttr"
                        "SetWrapperAttr"
                        "RemoveWrapperAttr"
                        "RemoveNode"
                        "RemoveRange"
                        "ReplaceFragment" ])
                  "the generated scripts reach every granular, wrapper, slot, and range arm"
          }

          test "the law goes red when the map or the addressing is perturbed" {
              let slotOf = Lowering.PropSlot.slotOf

              let wrongAttribute (kind: NodeKind<obj>) (field: string) =
                  match slotOf kind field with
                  | Some(Lowering.PropSlot.Attrs [ "class" ]) -> Some(Lowering.PropSlot.Attrs [ "data-class" ])
                  | slot -> slot

              let claimsTheTag (kind: NodeKind<obj>) (field: string) =
                  match kind, field with
                  | NodeKind.Heading _, "Level" -> Some(Lowering.PropSlot.Attrs [ "class" ])
                  | _ -> slotOf kind field

              let dropsTheRel (kind: NodeKind<obj>) (field: string) =
                  match kind, field with
                  | NodeKind.Link _, "Target" -> Some(Lowering.PropSlot.Attrs [ "target" ])
                  | _ -> slotOf kind field

              let wrapperAttrOnBody (dom: Dom.Element list) (patch: DomPatch) =
                  match patch with
                  | DomPatch.SetWrapperAttr(id, name, value) -> Dom.apply true dom (DomPatch.SetAttr(id, name, value))
                  | _ -> Dom.apply true dom patch

              let wrapperRemoveDropped (dom: Dom.Element list) (patch: DomPatch) =
                  match patch with
                  | DomPatch.RemoveWrapperAttr _ -> dom
                  | _ -> Dom.apply true dom patch

              let slotTextDropped (dom: Dom.Element list) (patch: DomPatch) =
                  match patch with
                  | DomPatch.SetSlotText _ -> dom
                  | _ -> Dom.apply true dom patch

              let rangeOffByOne (dom: Dom.Element list) (patch: DomPatch) =
                  match patch with
                  | DomPatch.RemoveRange(pid, start, count) ->
                      Dom.apply true dom (DomPatch.RemoveRange(pid, start, count - 1))
                  | _ -> Dom.apply true dom patch

              Expect.isTrue (lawHolds slotOf true) "the unperturbed law holds"
              Expect.isFalse (lawHolds wrongAttribute true) "an attribute named wrongly"
              Expect.isFalse (lawHolds claimsTheTag true) "a prop that moves the tag, claimed as an attribute"
              Expect.isFalse (lawHolds dropsTheRel true) "an attribute a prop moves, left out"
              Expect.isFalse (lawHolds slotOf false) "a granular patch landing on the wrapper"
              Expect.isFalse (lawHoldsWithApplier wrapperAttrOnBody) "SetWrapperAttr landing on the body"
              Expect.isFalse (lawHoldsWithApplier wrapperRemoveDropped) "RemoveWrapperAttr ignored"
              Expect.isFalse (lawHoldsWithApplier slotTextDropped) "SetSlotText ignored"
              Expect.isFalse (lawHoldsWithApplier rangeOffByOne) "RemoveRange count off by one"
          } ]

// ─── Phase 2527: the trait edits on the real renderer ───────────────────────

[<Tests>]
let traitTests =
    let heading: Node<obj> = Fuaran.markdown "h" "Revenue"
    let page (node: Node<obj>) = dash [ node ]

    let lowered (before: Node<obj>) (after: Node<obj>) : DomPatch list =
        Lowering.lowerScript serverRender before (TreeOpDiff.diff before after)

    testList
        "Lowering (trait edits)"
        [ test "an accessibility-only edit arrives as a patch carrying the ARIA attribute" {
              let labelled =
                  { heading with
                      Accessibility =
                          Some
                              { Defaults.Accessibility.empty with
                                  DescribedBy = Some "help-1" } }

              match lowered (page heading) (page labelled) with
              | [ DomPatch.ReplaceFragment("h", html) ] ->
                  Expect.stringContains html "aria-describedby=\"help-1\"" "the attribute is in the patch"
              | other -> failtestf "expected one fragment of the edited node, got %A" other

              match lowered (page labelled) (page heading) with
              | [ DomPatch.ReplaceFragment("h", html) ] ->
                  Expect.isFalse (html.Contains "aria-describedby") "removing the trait removes the attribute"
              | other -> failtestf "expected one fragment of the edited node, got %A" other
          }

          test "a tooltip-only edit arrives as a patch" {
              let hinted =
                  { heading with
                      Tooltip = Some(TextSource.Literal "Updated nightly.") }

              match lowered (page heading) (page hinted) with
              | [ DomPatch.ReplaceFragment("h", html) ] ->
                  Expect.stringContains html "Updated nightly." "the hint is in the patch"
              | other -> failtestf "expected one fragment of the edited node, got %A" other
          }

          test "every trait op of one node collapses into its one re-render" {
              let edited =
                  { heading with
                      Accessibility =
                          Some
                              { Defaults.Accessibility.empty with
                                  DescribedBy = Some "help-1" }
                      Tooltip = Some(TextSource.Literal "Updated nightly.")
                      Style =
                          Some
                              { Defaults.style with
                                  Tone = ToneVariant.Brand } }

              Expect.hasLength (TreeOpDiff.diff (page heading) (page edited)) 3 "style, accessibility, tooltip"

              match lowered (page heading) (page edited) with
              | [ DomPatch.ReplaceFragment("h", _) ] -> ()
              | other -> failtestf "expected one fragment of the edited node, got %A" other
          } ]

// ─── Phase 2537: AppendText lowering and 32,000-character streamed reading ──

[<Tests>]
let appendTextTests =
    testList
        "Phase 2537 - AppendText lowering and streamed-text cost"
        [ test "AppendText on literal Text lowers to DomPatch.AppendText and matches re-render" {
              let start = dash [ Fuaran.text "reply" "Hello" ]

              let ops =
                  [ TreeOp.AppendText(NodeId "reply", " <world> & ")
                    TreeOp.AppendText(NodeId "reply", "done") ]

              let patches = Lowering.lowerScript serverRender start ops

              Expect.equal
                  patches
                  [ DomPatch.AppendText("reply", " <world> & ")
                    DomPatch.AppendText("reply", "done") ]
                  "each delta lowers to one AppendText patch"

              let after =
                  ops
                  |> List.fold
                      (fun t op ->
                          match Fuaran.UI.Ops.Apply.apply op t with
                          | Ok t' -> t'
                          | Error e -> failtestf "apply failed: %A" e)
                      start

              let patched = patches |> List.fold (Dom.apply true) (Dom.parse (serverRender start))
              let rendered = Dom.parse (serverRender after)
              Expect.equal patched rendered "patched DOM equals re-rendered fragment"
          }

          test "AppendText on Markdown lowers to ReplaceFragment so parsed markup stays exact" {
              let start = dash [ Fuaran.markdown "reply" "Hello " ]
              let op = TreeOp.AppendText(NodeId "reply", "**world**")
              let patches = Lowering.lowerScript serverRender start [ op ]

              match patches with
              | [ DomPatch.ReplaceFragment("reply", html) ] ->
                  Expect.stringContains html "<strong>world</strong>" "parsed Markdown HTML is preserved"
              | other -> failtestf "expected ReplaceFragment for Markdown, got %A" other
          }

          test "Phase 2537 - streamed 32,000-character answer reading (2,000 x 16-char deltas)" {
              let deltaCount = 2_000
              let chunk = "streamed-token! " // 16 chars
              Expect.equal chunk.Length 16 "16-char delta"

              let textStart = dash [ Fuaran.text "reply" "" ]
              let mdStart = dash [ Fuaran.markdown "reply" "" ]

              // Warm up tiered JIT for both paths on throwaway trees before timing.
              for _ in 1..200 do
                  let t1 =
                      match Fuaran.UI.Ops.Apply.apply (TreeOp.AppendText(NodeId "reply", chunk)) textStart with
                      | Ok t -> t
                      | Error e -> failtestf "warmup failed: %A" e

                  let ps1 =
                      Lowering.lowerOp serverRender t1 (TreeOp.AppendText(NodeId "reply", chunk))

                  let _ = FrameWire.encodeSse { Seq = 1; Patches = ps1; Effects = [] }

                  let mdOp =
                      TreeOp.EditNode(
                          NodeId "reply",
                          NodeKind.Markdown
                              { Defaults.markdown with
                                  Text = TextSource.Literal chunk }
                      )

                  let t2 =
                      match Fuaran.UI.Ops.Apply.apply mdOp mdStart with
                      | Ok t -> t
                      | Error e -> failtestf "warmup failed: %A" e

                  let ps2 = Lowering.lowerOp serverRender t2 mdOp
                  let _ = FrameWire.encodeSse { Seq = 1; Patches = ps2; Effects = [] }
                  ()

              let measureStream (start: Node<obj>) (makeOp: int -> string -> TreeOp<obj>) =
                  let mutable tree = start
                  let mutable totalBytes = 0L
                  let mutable lastBytes = 0
                  let timesMs = Array.zeroCreate<float> deltaCount
                  let sw = System.Diagnostics.Stopwatch()
                  let sb = System.Text.StringBuilder(deltaCount * chunk.Length)

                  for i in 0 .. deltaCount - 1 do
                      sb.Append(chunk) |> ignore
                      let op = makeOp i (sb.ToString())
                      sw.Restart()

                      let nextTree =
                          match Fuaran.UI.Ops.Apply.apply op tree with
                          | Ok t -> t
                          | Error e -> failtestf "delta %d failed: %A" i e

                      let patches = Lowering.lowerOp serverRender nextTree op

                      let sse =
                          FrameWire.encodeSse
                              { Seq = i + 1
                                Patches = patches
                                Effects = [] }

                      sw.Stop()
                      tree <- nextTree
                      let bytes = System.Text.Encoding.UTF8.GetByteCount sse
                      totalBytes <- totalBytes + int64 bytes
                      lastBytes <- bytes
                      timesMs[i] <- sw.Elapsed.TotalMilliseconds

                  let meanMs = Array.average timesMs
                  let worstMs = Array.max timesMs
                  let sorted = Array.sort timesMs
                  let p95Ms = sorted[int (float (deltaCount - 1) * 0.95)]
                  let tail100MeanMs = timesMs[deltaCount - 100 ..] |> Array.average
                  meanMs, p95Ms, worstMs, tail100MeanMs, lastBytes, totalBytes

              let appendMean, appendP95, appendWorst, appendTail, appendLastBytes, appendTotalBytes =
                  measureStream textStart (fun _ _ -> TreeOp.AppendText(NodeId "reply", chunk))

              let replaceMean, replaceP95, replaceWorst, replaceTail, replaceLastBytes, replaceTotalBytes =
                  measureStream mdStart (fun _ full ->
                      TreeOp.EditNode(
                          NodeId "reply",
                          NodeKind.Markdown
                              { Defaults.markdown with
                                  Text = TextSource.Literal full }
                      ))

              printfn "Phase 2537 streamed-answer reading (32,000 chars = %d x 16-char deltas):" deltaCount

              printfn
                  "  AppendText (Text -> DomPatch.AppendText): mean=%.4f ms  p95=%.4f ms  tail100=%.4f ms  worst=%.4f ms  frame=%d B  total=%d B"
                  appendMean
                  appendP95
                  appendTail
                  appendWorst
                  appendLastBytes
                  appendTotalBytes

              printfn
                  "  Whole-node replace (Markdown -> ReplaceFragment): mean=%.4f ms  p95=%.4f ms  tail100=%.4f ms  worst=%.4f ms  frame@32k=%d B  total=%d B"
                  replaceMean
                  replaceP95
                  replaceTail
                  replaceWorst
                  replaceLastBytes
                  replaceTotalBytes

              // Structural assertions: AppendText frame size is constant O(|delta|) and orders of magnitude smaller than whole-node replace.
              Expect.isLessThan
                  appendLastBytes
                  200
                  "AppendText SSE frame is O(|delta|), under 200 bytes even at 32,000 chars"

              Expect.isGreaterThan
                  replaceLastBytes
                  32_000
                  "whole-node replace frame carries the full 32,000-char rendered HTML"

              Expect.isLessThan
                  appendTotalBytes
                  (replaceTotalBytes / 50L)
                  "AppendText total wire traffic is >50x smaller"

              Expect.isLessThan
                  appendTail
                  replaceTail
                  "AppendText tail latency at 32,000 chars beats whole-node Markdown re-render"
          } ]
