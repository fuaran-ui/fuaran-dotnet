module Fuaran.UI.ServerDriven.Lowering

open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.Ops.Introspect
open Fuaran.UI.Renderer

// ============================================================================
//  TreeOp → DomPatch lowering (Phase 152, Track B).
//
//  Joins Track A (the `TreeOp`-emitting diff) to Track B (the browser-applyable
//  `DomPatch` wire): a per-turn `TreeOp` list is lowered to the closure-free
//  `DomPatch`es the generic JS shim applies.
//
//  **Renderer injected, not depended on.** Structure-adding / content-changing
//  ops need a freshly-rendered HTML fragment; rather than take a hard dependency
//  on `Fuaran.UI.Renderer.Server` (Feliz.ViewEngine, server-only — which would
//  drag a non-Fable dep + the `Node<obj>` shape into this Fable-clean core), the
//  host injects a `renderFragment : Node<'Msg> -> string` (wired via
//  `Render.render` server-side). The "six portability rules" seam posture: the
//  lowering owns the op→patch mapping; the host owns HTML production.
//
//  **Floor lowering.** A content op (`EditNode` / `UpdateProp` / `UpdateStyle` /
//  `PatchStyle` / `UpdateState` / `UpdateAccessibility` / `UpdateTooltip` /
//  `ReplaceBinding`) re-renders the **changed
//  node** and emits `ReplaceFragment(id, html)` — targeted (only that node's
//  subtree, not the document; the Track-A diff already localised to the changed
//  node). The floor is always correct, and it is what a write gets unless the
//  granular arm below claims it.
//
//  **Granular lowering (Phase 2526 / Phase 3063).** A write the prop map or the
//  wrapper/slot/range arms cover needs no fragment render:
//    - `UpdateProp` on a mapped attribute → `SetAttr` per attribute it moves, or
//      `RemoveAttr` where the value cleared the attribute;
//    - `UpdateProp` on a text field holding a literal → `SetText`;
//    - `UpdateProp` on `Heading` of a `Disclosure` (or of an already-headed `Box`
//      or `SummaryList` in `lowerScript`) holding a literal → `SetSlotText` on
//      the `"heading"` slot;
//    - a text-only `EditNode` of a `Heading`, `Text`, or `Badge` → `SetText`, in
//      a script (`lowerScript`), the one reading that holds the node's old kind;
//    - `UpdateStyle` / `PatchStyle` in `lowerScript` when the node carries no
//      hydration island boundary, no host-bound tooltip, and no unmapped body
//      style delta → `SetWrapperAttr` / `RemoveWrapperAttr` for wrapper `class`
//      and `dir` (plus `SetAttr` on body `class` for mapped style-bearing bodies);
//    - consecutive `RemoveNode` ops removing >= 2 contiguous children of a
//      1-to-1 container (`Box`, `SummaryList`, `Disclosure`, `ScrollArea`) in
//      `lowerScript` → one `RemoveRange(parentId, start, count)`;
//    - an `UpdateState` that leaves a stateless node stateless → nothing, in a
//      script (the diff pairs every `EditNode` with one).
//  Everything else keeps the floor: a bound text (its value needs the host's
//  sources, which this core does not hold), a prop that moves the tag or the
//  element structure (such as `None <-> Some _` container headings), a URL
//  (`ReplaceBinding`, egress-checked by the host's render), unmapped body-style
//  changes, state and binding edits, and both trait edits: a node's accessibility
//  and tooltip land on its wrapper unless the kind forwards them to its body.
//
//  The map is `PropSlot.slotOf`, and it says WHERE a prop lands, never what it
//  renders as: the value is read off `ElementPlan`, the same plan the server
//  renderer emits, so the patch and the fragment cannot disagree. A node's
//  `data-fuaran-node-id` sits on its wrapper; the body element the plan describes
//  is the wrapper's first element child, and that is where the shim lands a
//  node-addressed `SetText` / `SetAttr` / `RemoveAttr`.
//
//  Structural ops lower directly:
//    - `RemoveNode`        → `DomPatch.RemoveNode`
//    - `ReorderChildren`   → `DomPatch.ReorderChildren` (same-parent DOM reorder)
//    - `MoveNode`          → `DomPatch.MoveNode` (identity-preserving relocate)
//    - `InsertChild child` → `InsertFragment(parent, pos, renderFragment child)` — `pos`
//      DERIVED from `newTree` (the ops append; the DOM still needs an index)
//    - `Batch ops`         → the concatenated lowering of its inner ops.
//
//  `newTree` is the post-apply tree — content ops look the freshly-updated node
//  up by id (`findNode`) to render it. (A `RemoveNode`'s node is gone in
//  `newTree`, correctly — it renders nothing.)
// ============================================================================

let private raw (NodeId s) : string = s

// ─── The prop map (Phase 2526) ──────────────────────────────────────────────

/// Where one prop lands on a node's body element.
[<RequireQualifiedAccess>]
type PropSlot =
    /// The body element's whole text, written from this source.
    | Text of TextSource
    /// These attributes of the body element. A prop may move more than one:
    /// a link's `target` decides its `rel`.
    | Attrs of string list

[<RequireQualifiedAccess>]
module PropSlot =
    /// The prop map. A kind or field not listed keeps the floor.
    let slotOf (kind: NodeKind<'Msg>) (field: string) : PropSlot option =
        match kind, field with
        | NodeKind.Heading spec, "Text" -> Some(PropSlot.Text spec.Text)
        | NodeKind.Text spec, "Text" -> Some(PropSlot.Text spec.Text)
        | NodeKind.Badge spec, "Label" -> Some(PropSlot.Text spec.Label)
        // A declared affordance stamps annotations read off the button's own
        // fields, an icon makes the label one child of two, and a non-empty menu
        // renders `<details>` / split-button DOM.
        | NodeKind.Button spec, "Label" when spec.Icon.IsNone && spec.Affordance.IsNone && List.isEmpty spec.Menu ->
            Some(PropSlot.Text spec.Label)
        | NodeKind.Icon _, "Icon" -> Some(PropSlot.Attrs [ "data-icon" ])
        | NodeKind.Icon _, "Size" -> Some(PropSlot.Attrs [ "class" ])
        | NodeKind.Icon _, "Label" -> Some(PropSlot.Attrs [ "role"; "aria-label"; "aria-hidden" ])
        // A protected link's anchor is pre-built markup inside its wrap.
        | NodeKind.Link spec, "Label" when spec.Protection.IsNone -> Some(PropSlot.Text spec.Label)
        | NodeKind.Link spec, "Rel" when spec.Protection.IsNone -> Some(PropSlot.Attrs [ "rel" ])
        | NodeKind.Link spec, "Target" when spec.Protection.IsNone -> Some(PropSlot.Attrs [ "target"; "rel" ])
        | NodeKind.Link spec, "Download" when spec.Protection.IsNone -> Some(PropSlot.Attrs [ "download" ])
        | _ -> None

    /// The body plan the server renderer emits for a mapped kind, under no
    /// sources: every value this module reads from it is independent of them
    /// (a `Text` slot is taken only for a literal).
    let private bodyPlan (style: SemanticStyle) (kind: NodeKind<'Msg>) : ElementPlan.Plan<unit> option =
        let sources = BindingResolver.empty

        match kind with
        | NodeKind.Heading spec -> Some(ElementPlan.DisplayPlan.heading sources style spec)
        | NodeKind.Text spec -> Some(ElementPlan.DisplayPlan.text sources spec)
        | NodeKind.Badge spec -> Some(ElementPlan.DisplayPlan.badge sources style spec)
        | NodeKind.Icon spec -> Some(ElementPlan.DisplayPlan.icon style spec)
        | NodeKind.Button spec -> Some(ElementPlan.InputPlan.button sources style spec [])
        | NodeKind.Link spec ->
            let context: ElementPlan.PlanContext<'Msg, unit> =
                { Sources = sources
                  Csp = Csp.Permissive
                  Collector = None
                  Egress = Sanitize.permissiveEgress
                  NodeId = ""
                  Child = fun _ -> ElementPlan.Plan.Nothing }

            Some(ElementPlan.MediaPlan.link context spec [])
        | _ -> None

    let private attribute (body: ElementPlan.ElementSpec<unit>) (name: string) : string option =
        body.Props
        |> List.tryPick (function
            | ElementPlan.Prop.Attr(n, value) when n = name -> Some value
            | ElementPlan.Prop.Flag n when n = name -> Some ""
            | _ -> None)

    /// The patches that take the node's rendered body to `node`'s, for one
    /// slot; `None` when the plan does not bear the slot out.
    let patches (node: Node<'Msg>) (slot: PropSlot) : DomPatch list option =
        let style = node.Style |> Option.defaultValue Fuaran.UI.Defaults.style

        match slot, bodyPlan style node.Kind with
        | PropSlot.Text(TextSource.Literal _),
          Some(ElementPlan.Plan.Element { Content = ElementPlan.Content.Text text }) ->
            Some [ DomPatch.SetText(node.Id, text) ]
        | PropSlot.Attrs names, Some(ElementPlan.Plan.Element body) ->
            Some
                [ for name in names ->
                      match attribute body name with
                      | Some value -> DomPatch.SetAttr(node.Id, name, value)
                      | None -> DomPatch.RemoveAttr(node.Id, name) ]
        | _ -> None

    /// The `SetText` of an `EditNode` that moved `after`'s text and nothing else
    /// the body shows. Only the kinds whose every field reaches the plan: a
    /// bound or closure-bearing field could differ under an equal plan.
    let textOnlyEdit (before: Node<'Msg>) (after: Node<'Msg>) : DomPatch list option =
        match before.Kind, after.Kind with
        | NodeKind.Heading a, NodeKind.Heading b when a.Level = b.Level -> patches after (PropSlot.Text b.Text)
        | NodeKind.Text _, NodeKind.Text b -> patches after (PropSlot.Text b.Text)
        | NodeKind.Badge _, NodeKind.Badge b -> patches after (PropSlot.Text b.Label)
        | _ -> None

let private stateless (node: Node<'Msg>) : bool =
    match node.State with
    | None -> true
    | Some state -> state.OnLoading.IsNone && state.OnEmpty.IsNone && state.OnError.IsNone

let private tooltipSourceIndependent (node: Node<'Msg>) : bool =
    match node.Tooltip with
    | None
    | Some(TextSource.Literal _) -> true
    | Some(TextSource.Bound _)
    | Some(TextSource.I18n _) -> false

let private containerHeadingPatches
    (bothSides: NodeId -> (Node<'Msg> * Node<'Msg>) option)
    (newTree: Node<'Msg>)
    (id: NodeId)
    : DomPatch list option =
    match findNode id newTree with
    | Some { Kind = NodeKind.Disclosure { Heading = TextSource.Literal text } } ->
        Some [ DomPatch.SetSlotText(raw id, "heading", text) ]
    | _ ->
        match bothSides id with
        | Some({ Kind = NodeKind.Box { Heading = Some _ } },
               { Kind = NodeKind.Box { Heading = Some(TextSource.Literal text) } })
        | Some({ Kind = NodeKind.SummaryList { Heading = Some _ } },
               { Kind = NodeKind.SummaryList { Heading = Some(TextSource.Literal text) } }) ->
            Some [ DomPatch.SetSlotText(raw id, "heading", text) ]
        | _ -> None

let private changedBodyClassPatches (before: Node<'Msg>) (after: Node<'Msg>) : DomPatch list option =
    let slot = PropSlot.Attrs [ "class" ]

    match PropSlot.patches before slot, PropSlot.patches after slot with
    | Some b, Some a when b = a -> Some []
    | _, Some a -> Some a
    | _, None -> None

let private styleBodyPatches (before: Node<'Msg>) (after: Node<'Msg>) : DomPatch list option =
    let s1 = before.Style |> Option.defaultValue Fuaran.UI.Defaults.style
    let s2 = after.Style |> Option.defaultValue Fuaran.UI.Defaults.style

    match after.Kind with
    | NodeKind.Heading _ ->
        if s1.Role = s2.Role then
            Some []
        else
            changedBodyClassPatches before after
    | NodeKind.Badge _
    | NodeKind.Icon _ ->
        if s1.Tone = s2.Tone then
            Some []
        else
            changedBodyClassPatches before after
    | NodeKind.Button spec ->
        if s1.Appearance = s2.Appearance && s1.Tone = s2.Tone then
            Some []
        elif spec.Affordance.IsNone && List.isEmpty spec.Menu then
            changedBodyClassPatches before after
        else
            None
    | NodeKind.Metric _
    | NodeKind.Callout _
    | NodeKind.Progress _
    | NodeKind.Toast _ -> if s1.Tone = s2.Tone then Some [] else None
    | NodeKind.Fact _ ->
        if s1.Tone = s2.Tone && s1.Emphasis = s2.Emphasis then
            Some []
        else
            None
    | NodeKind.LabelValueRow _ -> if s1.Emphasis = s2.Emphasis then Some [] else None
    | _ -> Some []

let private stylePatches (before: Node<'Msg>) (after: Node<'Msg>) : DomPatch list option =
    if
        Fuaran.UI.Node.islandId before <> None
        || Fuaran.UI.Node.islandId after <> None
        || not (tooltipSourceIndependent before)
        || not (tooltipSourceIndependent after)
    then
        None
    else
        match styleBodyPatches before after with
        | None -> None
        | Some bodyPatches ->
            let r1 = ElementPlan.NodePlan.route BindingResolver.empty before
            let r2 = ElementPlan.NodePlan.route BindingResolver.empty after
            let s1 = before.Style |> Option.defaultValue Fuaran.UI.Defaults.style
            let s2 = after.Style |> Option.defaultValue Fuaran.UI.Defaults.style

            let dir1 =
                Accessibility.bidiAttributes before.Kind s1 |> List.tryHead |> Option.map snd

            let dir2 =
                Accessibility.bidiAttributes after.Kind s2 |> List.tryHead |> Option.map snd

            let wrapperPatches =
                [ if r1.ClassName <> r2.ClassName then
                      yield DomPatch.SetWrapperAttr(after.Id, "class", r2.ClassName)
                  if dir1 <> dir2 then
                      match dir2 with
                      | Some d -> yield DomPatch.SetWrapperAttr(after.Id, "dir", d)
                      | None -> yield DomPatch.RemoveWrapperAttr(after.Id, "dir") ]

            Some(wrapperPatches @ bodyPatches)

/// `lowerOp` under an explicit map, reading `oldTree` where the caller holds the
/// tree the op was applied to. The law perturbs the map through this.
let rec lowerOpWith<'Msg>
    (slotOf: NodeKind<'Msg> -> string -> PropSlot option)
    (renderFragment: Node<'Msg> -> string)
    (oldTree: Node<'Msg> option)
    (newTree: Node<'Msg>)
    (op: TreeOp<'Msg>)
    : DomPatch list =
    // The DOM genuinely needs an insertion index — but it is DERIVED here, at the
    // boundary that needs it, from the post-apply tree, rather than carried through
    // the op vocabulary. `InsertChild` / `MoveNode` append, so the landed child is
    // last under its new parent. ONE fallback when it cannot be found (Phase 2071):
    // the APPEND position, the parent's child count — 0 under a missing parent or
    // a childless kind, where the patch is a no-op client-side anyway. (A child
    // absent from a found parent used to get `len-1`, which the shim reads as
    // "before the last child".)
    let landedIndex (parentId: NodeId) (childId: NodeId) : int =
        let kids =
            findNode parentId newTree
            |> Option.bind (fun parent -> getChildren parent.Kind)
            |> Option.defaultValue []

        kids
        |> List.tryFindIndex (fun c -> NodeId c.Id = childId)
        |> Option.defaultValue (List.length kids)

    let reRender (id: NodeId) : DomPatch list =
        match findNode id newTree with
        | Some node -> [ DomPatch.ReplaceFragment(raw id, renderFragment node) ]
        | None -> []

    // The node as it stands before the op and after it, where both are held.
    let bothSides (id: NodeId) : (Node<'Msg> * Node<'Msg>) option =
        match oldTree |> Option.bind (findNode id), findNode id newTree with
        | Some before, Some after -> Some(before, after)
        | _ -> None

    match op with
    | TreeOp.RemoveNode id -> [ DomPatch.RemoveNode(raw id) ]
    | TreeOp.ReorderChildren(parentId, orderedIds) ->
        [ DomPatch.ReorderChildren(raw parentId, orderedIds |> List.map raw) ]
    | TreeOp.MoveNode(id, newParentId) -> [ DomPatch.MoveNode(raw id, raw newParentId, landedIndex newParentId id) ]
    | TreeOp.InsertChild(parentId, child) ->
        [ DomPatch.InsertFragment(raw parentId, landedIndex parentId (NodeId child.Id), renderFragment child) ]
    | TreeOp.UpdateProp(id, field, _) ->
        let mapped =
            findNode id newTree
            |> Option.bind (fun node -> slotOf node.Kind field |> Option.bind (PropSlot.patches node))

        match mapped with
        | Some patches -> patches
        | None when field = "Heading" ->
            containerHeadingPatches bothSides newTree id
            |> Option.defaultWith (fun () -> reRender id)
        | None -> reRender id
    | TreeOp.EditNode(id, _) ->
        bothSides id
        |> Option.bind (fun (before, after) -> PropSlot.textOnlyEdit before after)
        |> Option.defaultWith (fun () -> reRender id)
    | TreeOp.UpdateState(id, _) ->
        match bothSides id with
        | Some(before, after) when stateless before && stateless after -> []
        | _ -> reRender id
    | TreeOp.UpdateStyle(id, _)
    | TreeOp.PatchStyle(id, _) ->
        bothSides id
        |> Option.bind (fun (before, after) -> stylePatches before after)
        |> Option.defaultWith (fun () -> reRender id)
    | TreeOp.UpdateAccessibility(id, _)
    | TreeOp.UpdateTooltip(id, _)
    | TreeOp.ReplaceBinding(id, _, _) -> reRender id
    // Phase 2537 — streamed text on a plain literal `Text` node lowers to
    // `DomPatch.AppendText` (O(|delta|) wire bytes and DOM work, zero render).
    // `Markdown`'s body is parsed HTML (`Content.InnerHtml`), so appending raw
    // text to its body would break DOM equivalence; it keeps the floor.
    | TreeOp.AppendText(id, delta) ->
        match findNode id newTree with
        | Some { Kind = NodeKind.Text { Text = TextSource.Literal _ } } -> [ DomPatch.AppendText(raw id, delta) ]
        | _ -> reRender id
    // Whole-tree swap: re-render the new root fragment (= replace all content),
    // addressed at the root the page HOLDS — a new root may carry another id
    // (Phase 2528; the `server-driven/` family's ReplaceRoot cases).
    | TreeOp.ReplaceRoot node ->
        match oldTree, findNode (NodeId node.Id) newTree with
        | Some old, Some fresh -> [ DomPatch.ReplaceFragment(old.Id, renderFragment fresh) ]
        | _ -> reRender (NodeId node.Id)
    | TreeOp.Batch ops -> ops |> List.collect (lowerOpWith slotOf renderFragment oldTree newTree)

/// Lower one `TreeOp` to its `DomPatch`es. `renderFragment` renders a node's
/// HTML (host-injected); `newTree` is the post-apply tree.
let lowerOp<'Msg> (renderFragment: Node<'Msg> -> string) (newTree: Node<'Msg>) (op: TreeOp<'Msg>) : DomPatch list =
    lowerOpWith PropSlot.slotOf renderFragment None newTree op

/// Lower a `TreeOp` list to the `DomPatch` list the shim applies, in order,
/// reading every op against the ONE post-apply tree `newTree`. Exact for a
/// single op, and for a list whose inserts and moves land where they stay and
/// whose content ops re-render nodes no later op restructures. A whole diff
/// script is not such a list — `lowerScript` is its lowering.
let lower<'Msg> (renderFragment: Node<'Msg> -> string) (newTree: Node<'Msg>) (ops: TreeOp<'Msg> list) : DomPatch list =
    ops |> List.collect (lowerOp renderFragment newTree)

let private isOneToOneRangeContainer (kind: NodeKind<'Msg>) : bool =
    match kind with
    | NodeKind.Box _
    | NodeKind.SummaryList _
    | NodeKind.Disclosure _
    | NodeKind.ScrollArea _ -> true
    | _ -> false

let rec private tryRangeRemovalTarget (treeBefore: Node<'Msg>) (targetId: NodeId) : (string * int) option =
    let childrenOpt = getChildren treeBefore.Kind

    let direct =
        match childrenOpt with
        | Some kids when
            isOneToOneRangeContainer treeBefore.Kind
            && (kids |> List.forall (fun c -> c.Visible.IsNone))
            ->
            kids
            |> List.tryFindIndex (fun c -> NodeId c.Id = targetId)
            |> Option.map (fun idx -> treeBefore.Id, idx)
        | _ -> None

    match direct with
    | Some hit -> Some hit
    | None ->
        match childrenOpt with
        | Some kids -> kids |> List.tryPick (fun c -> tryRangeRemovalTarget c targetId)
        | None -> None

type private PendingRemoval =
    { FirstChildId: string
      ParentId: string
      Start: int
      Count: int }

let private flushPendingRemoval (pending: PendingRemoval option) (chunks: DomPatch list list) : DomPatch list list =
    match pending with
    | None -> chunks
    | Some p when p.Count = 1 -> [ DomPatch.RemoveNode p.FirstChildId ] :: chunks
    | Some p -> [ DomPatch.RemoveRange(p.ParentId, p.Start, p.Count) ] :: chunks

let rec private flattenOps<'Msg> (ops: TreeOp<'Msg> list) : TreeOp<'Msg> list =
    ops
    |> List.collect (function
        | TreeOp.Batch inner -> flattenOps inner
        | op -> [ op ])

/// Lower a whole `TreeOp` script — a `TreeOpDiff.diff` result — applied to
/// `oldTree`, reading each op against the tree as it stands right AFTER that op
/// (Phase 2304). The DOM the shim patches is the tree the script has built so
/// far, so this is the reading under which every patch addresses what the DOM
/// holds: an insert's or move's landed index is its index at that step (the
/// append position), not its final index among siblings a later removal has
/// yet to drop, and a container re-rendered by an early content op renders the
/// children it holds at that step, which the later structural patches then
/// rearrange. Core's diff orders a script so that holds by construction —
/// content of containers first, inserts and moves, removals, reorders, then
/// content of leaves — which `lower` against the final tree does not
/// tolerate. An op the apply engine refuses lowers to nothing and leaves the
/// tree as it was.
let private lowerSteps<'Msg>
    (slotOf: NodeKind<'Msg> -> string -> PropSlot option)
    (renderFragment: Node<'Msg> -> string)
    (tree: Node<'Msg>)
    (ops: TreeOp<'Msg> list)
    : DomPatch list list * Node<'Msg> =
    // Chunks accumulate newest-first, so a long script stays linear.
    let chunks, pending, finalTree =
        flattenOps ops
        |> List.fold
            (fun (chunks: DomPatch list list, pending: PendingRemoval option, t: Node<'Msg>) op ->
                match Fuaran.UI.Ops.Apply.apply op t with
                | Error _ -> chunks, pending, t
                | Ok t' ->
                    match op with
                    | TreeOp.RemoveNode targetId ->
                        match tryRangeRemovalTarget t targetId with
                        | Some(parentId, idx) ->
                            match pending with
                            | Some p when p.ParentId = parentId && idx = p.Start ->
                                chunks, Some { p with Count = p.Count + 1 }, t'
                            | Some p when p.ParentId = parentId && idx = p.Start - 1 ->
                                chunks,
                                Some
                                    { p with
                                        Start = p.Start - 1
                                        Count = p.Count + 1 },
                                t'
                            | otherPending ->
                                let chunks' = flushPendingRemoval otherPending chunks

                                chunks',
                                Some
                                    { FirstChildId = raw targetId
                                      ParentId = parentId
                                      Start = idx
                                      Count = 1 },
                                t'
                        | None ->
                            let chunks' = flushPendingRemoval pending chunks
                            [ DomPatch.RemoveNode(raw targetId) ] :: chunks', None, t'
                    | _ ->
                        let chunks' = flushPendingRemoval pending chunks
                        lowerOpWith slotOf renderFragment (Some t) t' op :: chunks', None, t')
            ([], None, tree)

    flushPendingRemoval pending chunks, finalTree

let private singleNodePatchTarget (patch: DomPatch) : string option =
    match patch with
    | DomPatch.SetAttr(id, _, _)
    | DomPatch.RemoveAttr(id, _)
    | DomPatch.SetWrapperAttr(id, _, _)
    | DomPatch.RemoveWrapperAttr(id, _)
    | DomPatch.SetText(id, _)
    | DomPatch.AppendText(id, _)
    | DomPatch.SetSlotText(id, _, _)
    | DomPatch.ReplaceFragment(id, _) -> Some id
    | DomPatch.InsertFragment _
    | DomPatch.RemoveNode _
    | DomPatch.RemoveRange _
    | DomPatch.ReorderChildren _
    | DomPatch.MoveNode _ -> None

/// Any single-node patch on `a` followed immediately by a `ReplaceFragment` of
/// `a` ships for nothing: the replacement renders `a` as it stands after both.
let private supersede (patches: DomPatch list) : DomPatch list =
    List.foldBack
        (fun patch kept ->
            match singleNodePatchTarget patch, kept with
            | Some a, DomPatch.ReplaceFragment(b, _) :: _ when a = b -> kept
            | _ -> patch :: kept)
        patches
        []

/// `lowerScript` under an explicit map.
let lowerScriptWith<'Msg>
    (slotOf: NodeKind<'Msg> -> string -> PropSlot option)
    (renderFragment: Node<'Msg> -> string)
    (oldTree: Node<'Msg>)
    (ops: TreeOp<'Msg> list)
    : DomPatch list =
    lowerSteps slotOf renderFragment oldTree ops
    |> fst
    |> List.rev
    |> List.concat
    |> supersede

/// `lowerSteps` from `oldTree` — the lowering of a diff script (see above).
let lowerScript<'Msg>
    (renderFragment: Node<'Msg> -> string)
    (oldTree: Node<'Msg>)
    (ops: TreeOp<'Msg> list)
    : DomPatch list =
    lowerScriptWith PropSlot.slotOf renderFragment oldTree ops
