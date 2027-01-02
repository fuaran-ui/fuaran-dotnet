module internal Fuaran.UI.Renderer.RenderLayout

#nowarn "67"

open Fuaran.UI.Renderer.ReactBinding
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Telemetry.Abstractions
open Fuaran.UI.Renderer.RenderPrimitives
open Fuaran.UI.Renderer.RenderMemo
open Fuaran.UI.Renderer.RenderControls

// The `Custom` content-hash verdict + the host-configured strictness floor live
// in `Fuaran.UI.Renderer.CustomHash` (Phase 783), because the SERVER renderer
// needs exactly the same verdict from exactly the same floor. Abbreviated here
// so the dispatch body below reads unchanged.
type private CustomHashOutcome = CustomHash.CustomHashOutcome

/// Structured warn-channel payload for a hash mismatch. Hosts that route
/// `IFuaranRuntime.Warn` through their observability stack can pattern-
/// match on the `FuaranCustomHashMismatch` discriminator. JSON-shaped
/// single-line string so log-tail tooling stays readable.
let private formatHashMismatchPayload
    (moduleId: string)
    (componentId: string)
    (expected: ContentHash option)
    (actual: ContentHash option)
    : string =
    let renderHash (h: ContentHash option) =
        match h with
        | Some h -> sprintf "%s:%s" h.Algorithm h.Hash
        | None -> "(none)"

    sprintf
        "{ \"kind\": \"FuaranCustomHashMismatch\", \"moduleId\": \"%s\", \"componentId\": \"%s\", \"expected\": \"%s\", \"actual\": \"%s\" }"
        moduleId
        componentId
        (renderHash expected)
        (renderHash actual)

/// The fallbacks of the `ErrorBoundary` nodes whose child subtree is being
/// rendered right now, innermost first (Phase 2513). A DOM-mount `Custom` fails
/// AFTER the render that built it, in its mount or update, so the boundary's
/// synchronous catch never sees it; the `Custom` arm takes the innermost entry
/// while it builds the node and the mount renders it if it fails. Pushed and
/// popped by the `ErrorBoundary` arm around its child's render, which is
/// synchronous, so the stack is empty between renders. Each entry takes the
/// failure message and the correlation id the failure was reported under.
let mutable private boundaryFallbacks: (string -> string -> RenderedElement) list =
    []

#if FABLE_COMPILER
/// Fable-side post-paint DOM walk. setTimeout(0) defers past React's
/// commit phase; the walk then scans the subtree of the node's own wrapper
/// (found by its `data-fuaran-node-id`) for declared `exposedNodeIds`.
/// Re-schedules on every render — debouncing is the host's concern via the
/// `Warn` channel.
let private scheduleExposedNodeIdsVerification
    (parentNodeId: string)
    (expectedIds: string list)
    (runtime: Runtime.IFuaranRuntime)
    : unit =
    Browser.Dom.window.setTimeout (
        (fun () ->
            try
                let selector = sprintf "[data-fuaran-node-id=\"%s\"]" parentNodeId
                let wrapper = Browser.Dom.document.querySelector selector

                if isNull wrapper then
                    runtime.Warn(
                        sprintf "Exposed-NodeIds verification: node wrapper '%s' not found in DOM." parentNodeId
                    )
                else
                    let descendants = wrapper.querySelectorAll "[data-fuaran-node-id]"

                    let presentIds =
                        [ for i in 0 .. descendants.length - 1 do
                              let el = descendants[i] :?> Browser.Types.Element
                              yield el.getAttribute "data-fuaran-node-id" ]
                        |> List.filter (fun s -> s <> parentNodeId && not (isNull s))
                        |> Set.ofList

                    for expected in expectedIds do
                        if not (Set.contains expected presentIds) then
                            runtime.Warn(
                                sprintf
                                    "Exposed-NodeIds verification: Custom '%s' declared exposed-id '%s' but no matching data-fuaran-node-id was emitted in the rendered DOM."
                                    parentNodeId
                                    expected
                            )
            with ex ->
                runtime.Warn(sprintf "Exposed-NodeIds verification threw for '%s': %s" parentNodeId ex.Message)),
        0
    )
    |> ignore
#else
/// .NET-side no-op — Browser.Dom is meaningless under `dotnet build` test
/// contexts. FUARAN053 covers the build-time AST-walk for the same
/// invariant.
let private scheduleExposedNodeIdsVerification
    (_parentNodeId: string)
    (_expectedIds: string list)
    (_runtime: Runtime.IFuaranRuntime)
    : unit =
    ()
#endif


// ─── The grid window viewport (Phase 1911) ─────────────────────────────────
//
// The interactive half of `windowStateKey` on the reference host. Phase 1892
// gave this renderer the READ — `renderGrid` presents the window the key holds
// and subscribes to the key — but nothing here ever WROTE it, so an F# client
// showed the first window forever. A grid declaring the key now renders inside
// a vertical scroll container that measures the visible rows on mount, on every
// render, on scroll and on resize, and writes `{"offset", "count"}` through the
// same `SetState` route the pager's `{"page": N}` takes. The measurement and the
// dedupe are `GridModel.stepWindowWriter` — pure, shared with the .NET
// tests, and parity-locked with the TS renderer's `GridWindowViewport` — so an
// unchanged window is never written and a write that re-renders cannot loop.
//
// The scroll extent of the whole range is kept by a spacer row before the
// window and one after it (none after where the total is unknown), so the
// scrollbar describes the set rather than the window. No `fuaran-*` class is
// minted: the container and spacers are structure, styled inline, exactly as
// the TS viewport styles them. A grid declaring no window key never reaches
// this component and emits byte-identical DOM to before; on .NET (no React) the
// call site renders the table without the viewport and writes nothing, which
// is the static-host rule.
//
// This component holds hooks, which the rest of this file deliberately does
// not; it is mounted through React's own `createElement` for the reason
// `ComboboxControl` and `PopoverSurface` are — a stable module-level function
// component, so its refs survive re-renders.
//
// Finding (Phase 1911, recorded where the next reader meets it): the phase's
// fourth task asked for "the F# client's window row" in `render-fidelity.json`
// to move from "reads" to "reads and writes". The manifest carries no such row
// — it declares per-NodeKind source / fallback / client-rich tiers, render
// obligations, intrinsic ARIA and speech rulings, and nothing about which host
// reads or writes a state key — so there was no row to move, and inventing a
// host-capability axis in that generated artefact is a wire-contract change,
// not a fidelity update.

/// Measure a grid viewport: `[| scrollTop; headHeight; rowHeight; clientHeight |]`,
/// a `0` wherever the element is missing or has no layout (the pure measure
/// then falls back as the TS viewport does).
[<Fable.Core.Emit("""(function(el){
  if (el == null) return [0, 0, 0, 0];
  var row = el.querySelector('tbody > tr.fuaran-grid-row');
  var head = el.querySelector('thead');
  return [
    el.scrollTop || 0,
    head != null ? head.getBoundingClientRect().height : 0,
    row != null ? row.getBoundingClientRect().height : 0,
    el.clientHeight || 0
  ];
})($0)""")>]
let private measureGridViewport (el: obj) : float array = Fable.Core.Util.jsNative

/// Re-measure when the viewport is resized (the visible count changes). A host
/// without `ResizeObserver` (an older test DOM) keeps the scroll and render
/// triggers and loses only this one.
[<Fable.Core.Emit("""(function(el, onResize){
  if (el == null || typeof ResizeObserver === 'undefined') return function(){};
  var observer = new ResizeObserver(function(){ onResize(); });
  observer.observe(el);
  return function(){ observer.disconnect(); };
})($0, $1)""")>]
let private observeViewportResize (el: obj) (onResize: unit -> unit) : unit -> unit = Fable.Core.Util.jsNative


type GridWindowViewportProps =
    {| offset: int
       presentedCount: int
       total: int option
       colSpan: int
       windowKey: string
       current: GridModel.RowWindow option
       write: string -> JVal -> unit
       renderTable: RenderedElement list -> RenderedElement list -> RenderedElement |}

let renderGridWindowViewport (props: GridWindowViewportProps) : RenderedElement =
    let viewportRef = React.useElementRef ()

    let rowHeight, setRowHeight = React.useState GridModel.defaultWindowRowHeightPx

    let lastWritten = React.useRef (None: GridModel.RowWindow option)

    let measure () =
        match viewportRef.current with
        | None -> ()
        | Some el ->
            let m = measureGridViewport (box el)
            let measured = m[2]

            if measured > 0.0 && measured <> rowHeight then
                setRowHeight measured

            let written, write =
                GridModel.stepWindowWriter
                    (Some props.windowKey)
                    props.current
                    lastWritten.current
                    { ScrollTop = m[0]
                      HeaderHeight = m[1]
                      RowHeight = (if measured > 0.0 then measured else rowHeight)
                      ViewportHeight = m[3] }

            lastWritten.current <- written
            write |> Option.iter (fun (key, descriptor) -> props.write key descriptor)

    // The latest closure, so the scroll handler and the resize observer (bound
    // once) always measure against this render's `current`.
    let measureRef = React.useRef measure
    measureRef.current <- measure

    // After every render: a re-render with an unchanged viewport writes nothing.
    React.useEffect (fun () -> measureRef.current ())

    // A resized viewport changes the visible count.
    React.useEffect (
        (fun () ->
            match viewportRef.current with
            | None -> (fun () -> ())
            | Some el -> observeViewportResize (box el) (fun () -> measureRef.current ())),
        [||]
    )

    let spacer (rows: int) : RenderedElement list =
        if rows > 0 then
            [ Html.tr
                  [ prop.custom ("aria-hidden", "true")
                    prop.style [ style.custom ("height", string (float rows * rowHeight) + "px") ]
                    prop.children [ Html.td [ prop.colSpan props.colSpan ] ] ] ]
        else
            []

    let trailing =
        match props.total with
        | Some total -> max 0 (total - props.offset - props.presentedCount)
        | None -> 0

    Html.div
        [ prop.ref viewportRef
          prop.style
              [ style.custom ("overflowY", "auto")
                style.custom ("maxHeight", string GridModel.windowViewportMaxHeightPx + "px") ]
          prop.onScroll (fun _ -> measureRef.current ())
          prop.children [ props.renderTable (spacer props.offset) (spacer trailing) ] ]


#if FABLE_COMPILER
[<Fable.Core.Emit("(function(el){ return !el || (el.scrollHeight - el.scrollTop - el.clientHeight) <= 24; })($0)")>]
let private isNearScrollBottom (_el: obj) : bool = Fable.Core.Util.jsNative

[<Fable.Core.Emit("(function(el){ if (el) { el.scrollTop = el.scrollHeight; } })($0)")>]
let private scrollElementToEnd (_el: obj) : unit = Fable.Core.Util.jsNative

[<Fable.Core.Emit("""(function(t){
  if (!t || typeof t.tagName !== 'string') return false;
  var tag = t.tagName.toUpperCase();
  if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return true;
  return !!t.isContentEditable;
})($0)""")>]
let private isInteractiveKeyTarget (_target: obj) : bool = Fable.Core.Util.jsNative

type private FollowEndScrollAreaProps = {| render: Emit.Attach -> RenderedElement |}

let private renderFollowEndScrollArea (props: FollowEndScrollAreaProps) : RenderedElement =
    let scrollRef = React.useElementRef ()
    let pinnedRef = React.useRef true

    let onScroll () =
        match scrollRef.current with
        | None -> ()
        | Some el -> pinnedRef.current <- isNearScrollBottom (box el)

    React.useEffect (fun () ->
        if pinnedRef.current then
            match scrollRef.current with
            | None -> ()
            | Some el -> scrollElementToEnd (box el))

    props.render (fun point _ ->
        match point with
        | ElementPlan.Attach.ScrollFollowEnd -> [ prop.ref scrollRef; prop.onScroll (fun _ -> onScroll ()) ]
        | _ -> [])
#else
let private isInteractiveKeyTarget (_target: obj) : bool = false
#endif

/// The per-kind dispatch. Phase 2108 / 2278 — a planned kind is ONE behaviour
/// emitted twice: its arm is a call to the shared `ElementPlan` planner (the
/// display, layout and media kinds) plus, on the client, the resolver closure
/// that binds the plan's named attachment points. The six STRUCTURAL arms —
/// `ErrorBoundary`, `Switch`, `Custom`, `FragmentDecl`, `FragmentRef`, `Mount` —
/// stay here by nature (Phase 2278 ruling): they are walk control, deciding
/// which node renders and how (error suspension, case selection, fragment
/// expansion with cycle tracking, host renderer registries, guest loaders),
/// and the walk is each renderer's own; the leaf markup they emit is

let renderBox
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: BoxSpec<'Msg>)
    : RenderedElement =
    let attach (point: string) (_: string) : IReactProperty list =
        match point with
        | ElementPlan.Attach.BoxKeyDown ->
            [ prop.onKeyDown (fun (e: Browser.Types.KeyboardEvent) ->
                  match
                      spec.KeyBindings
                      |> List.tryFind (fun kb -> ElementPlan.boxKeyToken kb.Key = e.key)
                  with
                  | None -> ()
                  | Some kb ->
                      let inEditable = isInteractiveKeyTarget (box e.target) && kb.Key <> BoxKey.Escape

                      if not inEditable then
                          e.preventDefault ()
                          runAction ctx kb.Action) ]
        | _ -> []

    Emit.planWith attach (ElementPlan.LayoutPlan.box (planContext renderChild ctx parentNodeId) spec)

let renderSplitPanel
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: SplitPanelSpec<'Msg>)
    : RenderedElement =
    if spec.WeightStateKey.IsNone && spec.CollapsedStateKey.IsNone then
        Emit.plan (ElementPlan.LayoutPlan.splitPanel (planContext renderChild ctx parentNodeId) spec)
    else
        let resolved = ElementPlan.LayoutPlan.resolveSplitPanel ctx.Sources spec

        let leftNodes, rightNodes =
            match spec.Children with
            | [] -> [], []
            | a :: rest -> [ a ], rest

        let onResize (nextWeight: float) =
            match spec.WeightStateKey with
            | Some key when not (Fuaran.UI.StateKeyPolicy.isHostReserved key) ->
                runSynthesisedAction ctx (Action.SetState(key, Some(JFloat nextWeight), None))
            | _ -> ()

        let onToggleCollapse () =
            match spec.CollapsedStateKey with
            | Some key when not (Fuaran.UI.StateKeyPolicy.isHostReserved key) ->
                runSynthesisedAction ctx (Action.SetState(key, Some(JBool(not resolved.Collapsed)), None))
            | _ -> ()

        SplitPanelControl.render
            {| nodeId = parentNodeId
               cspMode = ctx.Policy.Csp
               resolved = resolved
               hasWeightKey = spec.WeightStateKey.IsSome
               hasCollapsedKey = spec.CollapsedStateKey.IsSome
               leftChildren = leftNodes |> List.map (renderChild ctx)
               rightChildren = rightNodes |> List.map (renderChild ctx)
               onResize = onResize
               onToggleCollapse = onToggleCollapse |}

let renderTabs
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: TabsSpec<'Msg>)
    : RenderedElement =
    let model = ElementPlan.TabsModel.ofSpec ctx.Sources spec

    // Selection: a declared `OnSelect` action wins, else the write-back to
    // `ActiveIndex`; the tag channel follows the same rule.
    let dispatchTabIndex (i: int) =
        match spec.OnSelect with
        | Some onSelect -> runAction ctx (onSelect i)
        | None -> writeBackTo ctx spec.ActiveIndex (Some(box i))

        match spec.OnSelectTag, spec.TabTags with
        | Some onTag, Some tags ->
            match List.tryItem i tags with
            | Some tag -> runAction ctx (onTag tag)
            | None -> ()
        | None, Some tags ->
            match spec.ActiveTag, List.tryItem i tags with
            | Some tagBinding, Some tag -> writeBackTo ctx tagBinding (Some(box tag))
            | _ -> ()
        | _ -> ()

    // Roving focus follows the selection (WAI-ARIA tabs pattern).
    let focusTab (i: int) : unit =
#if FABLE_COMPILER
        let el = Browser.Dom.document.getElementById (Ids.tab parentNodeId i)

        if not (isNull el) then
            el.focus ()
#else
        ignore i
#endif

    Emit.planWith
        (fun point key ->
            match point with
            | ElementPlan.Attach.TabSelect -> [ prop.onClick (fun _ -> dispatchTabIndex (int key)) ]
            | ElementPlan.Attach.TabsKeyDown ->
                [ prop.onKeyDown (fun (e: Browser.Types.KeyboardEvent) ->
                      match ElementPlan.TabsModel.keyTarget model e.key with
                      | Some i ->
                          e.preventDefault ()
                          dispatchTabIndex i
                          focusTab i
                      | None -> ()) ]
            | _ -> [])
        (ElementPlan.LayoutPlan.tabs (planContext renderChild ctx parentNodeId) spec model)

let renderSummaryList
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: SummaryListSpec<'Msg>)
    : RenderedElement =
    Emit.plan (ElementPlan.LayoutPlan.summaryList (planContext renderChild ctx parentNodeId) spec)

let renderDisclosure
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: DisclosureSpec<'Msg>)
    : RenderedElement =
    Emit.planWith
        (fun point _ ->
            match point with
            | ElementPlan.Attach.DisclosureToggle ->
                [ prop.custom (
                      "onToggle",
                      System.Func<Browser.Types.Event, unit>(fun (e: Browser.Types.Event) ->
                          let target = e.target :?> Browser.Types.HTMLElement
                          let isOpen = not (isNull (target.getAttribute "open"))

                          match spec.OnToggle with
                          | Some onToggle -> runAction ctx (onToggle isOpen)
                          | None -> writeBackTo ctx spec.Open (Some(box isOpen)))
                  ) ]
            | _ -> [])
        (ElementPlan.LayoutPlan.disclosure (planContext renderChild ctx parentNodeId) spec)

let renderStepper
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: StepperSpec<'Msg>)
    : RenderedElement =
    Emit.planWith
        (fun point key ->
            match point, spec.OnSelect with
            | ElementPlan.Attach.StepSelect, Some onSelect ->
                [ prop.onClick (fun _ -> runAction ctx (onSelect (int key))) ]
            | _ -> [])
        (ElementPlan.LayoutPlan.stepper (planContext renderChild ctx parentNodeId) spec)

let renderModal
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: ModalSpec<'Msg>)
    (semanticAttrs: (string * string) list)
    : RenderedElement =
    let pc = planContext renderChild ctx parentNodeId

    let dismiss () =
        match spec.OnDismiss with
        | Some action -> runAction ctx action
        | None -> writeBackTo ctx spec.Open (Some(box false))

    let attach (point: string) (_: string) : IReactProperty list =
        match point with
        | ElementPlan.Attach.ModalDismiss -> [ prop.onClick (fun _ -> dismiss ()) ]
        // Phase 2572 — the backdrop dismisses only on a click whose target IS
        // the overlay: a click inside the dialog bubbles here too, and must not
        // close it. The plan attaches this point only when the modal is
        // `Dismissable`.
        | ElementPlan.Attach.ModalOverlay ->
            [ prop.onClick (fun (e: Browser.Types.MouseEvent) ->
                  if obj.ReferenceEquals(e.target, e.currentTarget) then
                      dismiss ()) ]
        | _ -> []

    if spec.Modality = ModalityKind.Popover then
        // The popover's outer element is its positioning component (anchor
        // placement, light dismiss — see `PopoverSurface.fs`), which writes
        // the plan's outer attributes itself; the dialog surface is planned.
        PopoverSurface.surface
            {| className = Css.Class.Popover
               hidden = not (ElementPlan.LayoutPlan.modalOpen ctx.Sources spec)
               anchor = spec.Anchor
               dismissable = spec.Dismissable
               onDismiss = dismiss
               children = [ Emit.planWith attach (ElementPlan.LayoutPlan.popoverDialog pc spec) ] |}
    else
        Emit.planWith attach (ElementPlan.LayoutPlan.modalWith pc spec semanticAttrs)

let renderScrollArea
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: ScrollAreaSpec<'Msg>)
    : RenderedElement =
    let plan =
        ElementPlan.LayoutPlan.scrollArea (planContext renderChild ctx parentNodeId) spec

    if spec.FollowEnd then
#if FABLE_COMPILER
        ReactInterop.createComponent
            (box renderFollowEndScrollArea)
            (box {| render = fun attach -> Emit.planWith attach plan |})
#else
        Emit.plan plan
#endif
    else
        Emit.plan plan

let renderCallout (ctx: IRenderCtx<'Msg>) (style: SemanticStyle) (spec: CalloutSpec<'Msg>) : RenderedElement =
    Emit.planWith
        (fun point _ ->
            match point, spec.OnDismiss with
            | ElementPlan.Attach.CalloutDismiss, Some action -> [ prop.onClick (fun _ -> runAction ctx action) ]
            | _ -> [])
        (ElementPlan.DisplayPlan.callout ctx.Sources style spec)

let renderToast (ctx: IRenderCtx<'Msg>) (style: SemanticStyle) (spec: ToastSpec) : RenderedElement =
    Emit.plan (ElementPlan.DisplayPlan.toast ctx.Sources style spec)

let renderLink
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: LinkSpec)
    (semanticAttrs: (string * string) list)
    : RenderedElement =
    Emit.plan (ElementPlan.MediaPlan.link (planContext renderChild ctx parentNodeId) spec semanticAttrs)

let renderImage
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: ImageSpec)
    (semanticAttrs: (string * string) list)
    : RenderedElement =
    Emit.plan (ElementPlan.MediaPlan.image (planContext renderChild ctx parentNodeId) spec semanticAttrs)

let renderMedia
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: MediaSpec)
    (semanticAttrs: (string * string) list)
    : RenderedElement =
    Emit.plan (ElementPlan.MediaPlan.media (planContext renderChild ctx parentNodeId) spec semanticAttrs)

let renderEmbed
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: EmbedSpec)
    (semanticAttrs: (string * string) list)
    : RenderedElement =
    Emit.plan (ElementPlan.MediaPlan.embed (planContext renderChild ctx parentNodeId) spec semanticAttrs)

let renderTree (ctx: IRenderCtx<'Msg>) (spec: TreeSpec<'Msg>) : RenderedElement =
    // Phase 2290 — the markup is `ElementPlan.VisPlan.tree`, shared with the
    // server; this arm binds the row keyboard model and the label click.
    let treeState = ElementPlan.VisPlan.treeState ctx.Sources spec
    let expandedKeyNamed = treeState.ExpandedKeyNamed
    let expanded = treeState.Expanded
    // Write the open set back. The WHOLE set is written rather than a
    // per-row flag, because the specification fixes one shape for this slot
    // (an array of ids) and a host reading it must never have to reconcile
    // two spellings of the same fact.
    let setExpanded (ids: Set<string>) =
        match spec.ExpandedStateKey with
        | Some key ->
            let payload = JArr(ids |> Set.toList |> List.map JStr)
            runSynthesisedAction ctx (Action.SetState(key, Some payload, None))
        | None -> ()

    let toggle (itemId: string) (openIt: bool) =
        if expandedKeyNamed then
            setExpanded (
                if openIt then
                    Set.add itemId expanded
                else
                    Set.remove itemId expanded
            )

    // Selection is TWO independent effects, not a choice between them: a
    // declared handler runs, and a named key is written. A tree that wires
    // both wants both, and letting the handler suppress the write would
    // leave the key — the thing every other row's `aria-selected` is
    // computed from — silently stale.
    let select (itemId: string) =
        match spec.SelectionStateKey with
        | Some key -> runSynthesisedAction ctx (Action.SetState(key, Some(JStr itemId), None))
        | None -> ()

        match spec.OnSelect with
        | Some onSelect -> runAction ctx (onSelect itemId)
        | None -> ()

    // ── Focus movement ───────────────────────────────────────────────────
    //
    // Read off the DOM rather than recomputed from the spec, deliberately.
    // The rows a reader can move between are exactly the rows this render
    // put on the page, so asking the page is the one source that cannot
    // disagree with what is visible — a parallel walk of `spec.Items` would
    // be a second implementation of `visibleTreeItems`, free to drift from
    // the one that drew the tree.
    //
    // Every query is scoped to this tree's own root, so a tree nested inside
    // another host region never moves focus into a sibling widget.
    let rowsOf (el: Browser.Types.HTMLElement) : Browser.Types.HTMLElement list =
        match el.closest ".fuaran-tree" with
        | None -> []
        | Some root ->
            let nodes = root.querySelectorAll "[role=\"treeitem\"]"

            [ for i in 0 .. nodes.length - 1 -> nodes[i] :?> Browser.Types.HTMLElement ]

    let moveBy (el: Browser.Types.HTMLElement) (delta: int) =
        let rows = rowsOf el

        match rows |> List.tryFindIndex (fun r -> System.Object.ReferenceEquals(r, el)) with
        | Some i ->
            match List.tryItem (i + delta) rows with
            | Some target -> target.focus ()
            | None -> ()
        | None -> ()

    let moveToEdge (el: Browser.Types.HTMLElement) (last: bool) =
        match rowsOf el with
        | [] -> ()
        | rows -> (if last then List.last rows else List.head rows).focus ()

    // The parent ROW of a row — its nearest enclosing `treeitem`. Left on a
    // closed row goes here, which is what makes the hierarchy navigable
    // upward without a mouse.
    let moveToParent (el: Browser.Types.HTMLElement) =
        let rows = rowsOf el

        // Read off `aria-level` rather than walking `parentElement`, for the
        // reason the whole focus block reads off the DOM: the level a row
        // ANNOUNCES is the level a reader is told they are at, so navigating
        // by it cannot disagree with what assistive technology says. The
        // parent is the nearest PRECEDING row one level shallower.
        let levelOf (r: Browser.Types.HTMLElement) =
            let v = r.getAttribute "aria-level"

            if isNull v then
                1
            else
                match System.Int32.TryParse v with
                | true, n -> n
                | _ -> 1

        match rows |> List.tryFindIndex (fun r -> System.Object.ReferenceEquals(r, el)) with
        | Some i ->
            let mine = levelOf el

            rows
            |> List.truncate i
            |> List.rev
            |> List.tryFind (fun r -> levelOf r = mine - 1)
            |> Option.iter (fun (r: Browser.Types.HTMLElement) -> r.focus ())
        | None -> ()


    let rowOf (itemId: string) : ElementPlan.VisPlan.TreeRow =
        treeState.Rows
        |> Map.tryFind itemId
        |> Option.defaultValue { HasChildren = false; IsOpen = false }

    let onKey (itemId: string) (e: Browser.Types.KeyboardEvent) =
        let row = rowOf itemId
        let el = e.currentTarget :?> Browser.Types.HTMLElement
        let mutable handled = true

        match e.key with
        | "ArrowDown" -> moveBy el 1
        | "ArrowUp" -> moveBy el -1
        // The APG's two-press semantics, and the reason Right is not
        // simply "go to the first child": on a CLOSED parent the first
        // press OPENS and stays put, so the reader sees what they revealed
        // before being moved into it. A leaf does nothing at all rather
        // than swallowing the key.
        | "ArrowRight" ->
            if row.HasChildren && not row.IsOpen then toggle itemId true
            elif row.HasChildren && row.IsOpen then moveBy el 1
            else handled <- false
        // The mirror: an OPEN row closes, anything else walks up to its
        // parent. This is the movement a composition cannot offer at all —
        // the parent of a `Disclosure` is not a focusable thing.
        | "ArrowLeft" ->
            if row.HasChildren && row.IsOpen then
                toggle itemId false
            else
                moveToParent el
        | "Home" -> moveToEdge el false
        | "End" -> moveToEdge el true
        | "Enter"
        | " " -> select itemId
        | _ -> handled <- false

        if handled then
            e.preventDefault ()
            e.stopPropagation ()

    Emit.planWith
        (fun point itemId ->
            match point with
            | ElementPlan.Attach.TreeKeyDown -> [ prop.onKeyDown (onKey itemId) ]
            // The click lands on the LABEL, not the row, so clicking inside
            // an open branch acts on the row clicked rather than on every
            // ancestor containing it.
            | ElementPlan.Attach.TreeLabelClick ->
                [ prop.onClick (fun e ->
                      e.stopPropagation ()
                      let row = rowOf itemId

                      if row.HasChildren && expandedKeyNamed then
                          toggle itemId (not row.IsOpen)

                      select itemId) ]
            | _ -> [])
        (ElementPlan.VisPlan.tree ctx.Sources spec treeState)

let renderErrorBoundary
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (kind: NodeKind<'Msg>)
    (spec: ErrorBoundarySpec<'Msg>)
    : RenderedElement =
    // Render-time error boundary. The author wraps a subtree
    // they expect *may* fail under some inputs; this case catches throws
    // inside the child and substitutes the typed Fallback Node.
    //
    // Per-node-guard interplay: the boundary sets
    // `InErrorBoundary = true` for the child's render so the per-node
    // guard *suspends* — throws propagate up to this catch instead of
    // being absorbed by a fallback placeholder mid-subtree. That's
    // the whole point of authoring a boundary: opt into "I want the
    // FALLBACK subtree, not a placeholder where the bad leaf was". The
    // fallback then renders with `InErrorBoundary = false` so its own
    // children re-enable the per-node guard (a flaky fallback degrades
    // gracefully too, but not by escalating up to a grandparent
    // boundary — the boundary already absorbed responsibility).
    //
    // Nested boundaries: when the child subtree itself contains another
    // `ErrorBoundary`, the inner boundary's `InErrorBoundary = true`
    // override scopes locally — the inner catches its own subtree's
    // throws and the outer never sees them.
    //
    // A DOM-mount `Custom` in the child fails later, in its mount or update
    // (Phase 2513): it reaches this boundary through `boundaryFallbacks`,
    // which holds `renderFallback` while the child renders.
    let boundaryCtx = ctx.WithInErrorBoundary true

    let renderFallback (primaryMessage: string) (corrId: string) : RenderedElement =
        let fallbackCtx = ctx.WithInErrorBoundary false

        try
            renderChild fallbackCtx spec.Fallback
        with ex2 ->
            // Fallback itself threw — emit a secondary telemetry event
            // so the operator sees BOTH failures and falls back to a
            // bare-bones placeholder so something paints. The
            // correlation id from the primary failure threads through
            // to the placeholder so log filters can join the two.
            emitRenderFailureWithContext
                ctx.TelemetrySink
                ctx.SessionContext
                parentNodeId
                (nodeKindName kind + ".Fallback")
                ex2.Message
                RenderFailureSource.ErrorBoundary
            |> ignore

            Emit.plan (
                ElementPlan.NodePlan.renderFailure
                    parentNodeId
                    (nodeKindName kind + ".Fallback")
                    (RenderParity.boundaryDoubleFailureMessage primaryMessage ex2.Message)
                    corrId
            )

    try
        boundaryFallbacks <- renderFallback :: boundaryFallbacks

        try
            renderChild boundaryCtx spec.Child
        finally
            boundaryFallbacks <- List.tail boundaryFallbacks
    with ex ->
        let corrId =
            emitRenderFailureWithContext
                ctx.TelemetrySink
                ctx.SessionContext
                parentNodeId
                (nodeKindName kind)
                ex.Message
                RenderFailureSource.ErrorBoundary

        renderFallback ex.Message corrId

let renderSwitch
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (spec: SwitchSpec<'Msg>)
    : RenderedElement =
    // State-bound conditional child (Phase 392). Read the reactive state
    // value at `spec.StateKey` (scope-aware, mirroring `writeBackTo` /
    // `Action.SetState` routing), match its string form against each case in
    // order (first-match-wins), and render that case's child — else the
    // `Default`. The surface is subscribed to `spec.StateKey` via
    // `collectKeys`, so a global `Action.SetState` re-renders here
    // and re-selects the matching case with no bespoke dispatch path (FGP 3).
    let currentValue: string option =
        match spec.On with
        | Binding.State(key, dv) ->
            // The Phase 392 path, preserved verbatim: a State selector reads
            // the SCOPED StateStore (BindingResolver has no scope concept),
            // so fragment-expanded switches keep their per-scope state. A
            // 768-form defaultValue seeds the un-written key, mirroring the
            // Filter/Selection default law.
            let raw =
                match ctx.Policy.Scope with
                | Some scopeId -> (StateStore.forScope scopeId).Get key
                | None -> StateStore.get key

            match raw with
            | Some v -> Some(if isNull v then "" else string v)
            | None -> dv
        | Binding.Selection(nodeId, _, dv, fld) ->
            // Phase 768 — the driving case (032/c6): the branch follows the
            // clicked row with NO writer. The decoded accessor is the
            // identity, so project the raw row's field here exactly as the
            // resolver's JVal path does — unboxing a whole row at string
            // would throw.
            let projector: obj -> obj =
                match fld with
                | Some f -> Binding.projectSelectionField<obj> f
                | None -> id

            BindingResolver.tryResolve ctx.Sources (Binding.Selection(nodeId, projector, dv |> Option.map box, fld))
            |> Option.map (fun v -> if isNull v then "" else string v)
        | on ->
            // Filter / Static / Query / Now / Transform / Expr selectors
            // resolve through the SCALAR resolver at the string slot type.
            //
            // Fuaran-UI Phase 1535 — this was `tryResolve`, whose
            // `Binding.Transform` arm is row-only: it evaluates the pipeline
            // to a `Row seq` and `unbox`es that at `string`, so the one wire
            // spelling of "count > 3 ⇒ 'yes'" threw on .NET and silently
            // rendered the rows array under Fable — either way the switch
            // fell through to `Default`, with nothing anywhere saying why.
            // `resolveScalarText` reads the 1x1 result cell through the same
            // coercion every other text slot uses. Every other binding case
            // resolves exactly as it did before, so no shipped document
            // changes what it renders.
            BindingResolver.tryResolveScalarText ctx.Sources on
            |> Option.map (fun s -> if isNull (box s) then "" else s)

    // Fuaran-UI Phase 1535 — first-match-wins over BOTH kinds of case (a
    // literal `match` against the selector, a `when` predicate evaluated
    // here), through the one shared definition in `Renderer.Core` so this
    // renderer and the server renderer cannot drift on the order.
    let matched = BindingResolver.selectSwitchCase ctx.Sources currentValue spec.Cases

    let selected =
        match matched with
        | Some child -> renderChild ctx child
        | None -> renderChild ctx spec.Default

    // Phase 1122 — the STAGE, and it exists ONLY for the timed advance.
    //
    // The two transition tokens need no wrapper at all, which is worth
    // stating because reaching for one is the obvious first move. A
    // `Motion` token already lands as `fuaran-motion-{suffix}` on the
    // node's own outer wrapper (see `render` below), and a `Switch` whose
    // case changes REPLACES the child element — so the reference sheet's
    // `.fuaran-motion-cross-fade > *` rule animates the incoming child on
    // its own, with nothing here to arrange. Adding a wrapper for it would
    // have bought a second element, a hydration surface and a CSS selector
    // consumers would then depend on, for a behaviour the existing class
    // already carries.
    //
    // So a switch with no `AutoAdvanceMs` renders exactly what it rendered
    // before: the selected child, bare. Every pre-1122 tree keeps its DOM,
    // its selectors and its hydration by construction rather than by care.
    match spec.AutoAdvanceMs with
    | None -> selected
    | Some _ ->
        // The writer, and the ONE reason a declared interval can be inert:
        // auto-advance moves the switch's OWN key, so it exists only where
        // the selector IS that key. A `Selection` / `Filter` / `Query`
        // selector is driven by something else entirely, and writing into
        // it would mean the renderer inventing an owner for state the
        // document gave to another node. FUARAN128 reports the shape at
        // pre-emit so an author is told rather than left watching a
        // carousel that does not move.
        let advanceTo = switchAdvanceWriter ctx.Runtime ctx.Policy.Scope spec.On

        let advanceKeyReserved =
            match spec.On with
            | Binding.State(key, _) -> StateKeys.isReserved key
            | _ -> false

        SwitchStage.stage
            {| nodeId = parentNodeId
               className = "fuaran-switch-stage"
               autoAdvanceMs = spec.AutoAdvanceMs
               // Phase 1535 — the timed advance cycles the MATCH values,
               // which is the whole of what it can cycle: advancing writes
               // a string into the switch's own selector key, and a
               // predicate case is not selected by that key at all. A
               // when-only switch therefore has an empty rotation and does
               // not advance, which is what FUARAN128 already reports for
               // "a declared interval with nothing for a tick to do".
               matches = (spec.Cases |> List.choose _.Match)
               current = currentValue
               advanceTo = advanceTo
               advanceKeyReserved = advanceKeyReserved
               children = [ selected ] |}

let renderCustom
    (renderChild: ChildRenderer<'Msg>)
    (ctx: IRenderCtx<'Msg>)
    (parentNodeId: string)
    (state: StateBehaviour<'Msg>)
    (kind: NodeKind<'Msg>)
    (customSpec: CustomSpec)
    : RenderedElement =
    // The generated `CustomSpec` record replaces the old 5 inline case
    // fields — rebind them locally so the dispatch body reads unchanged.
    let moduleId = customSpec.ModuleId
    let componentId = customSpec.ComponentId
    let props = customSpec.Props
    let contentHash = customSpec.ContentHash
    // Dispatch through the runtime's SCOPE-CONSTRAINED Custom-renderer
    // surface (Phase 783). Bounded-escape verification:
    //   1. Scope check — the lookup is keyed by the render scope this tree
    //      is running under, so a tree cannot address a renderer registered
    //      for another surface. There is deliberately no cross-scope
    //      fallback: falling back would make the scoping advisory.
    //   2. Hash check (pre-dispatch) via TryGetCustomRendererInScope, under
    //      the host's strictness floor.
    //   3. Exposed-NodeIds DOM walk (post-mount) when the tree declares
    //      any. .NET-side: no-op (FUARAN053 covers build-time).
    // A host implementing `IFuaranRuntime` by hand that has not implemented
    // the scoped members gets the unregistered placeholder — fail closed;
    // "unimplemented" is a kind of unregistered.

    // Phase 2897 — the two elements a node that renders no body emits are
    // `RenderParity`'s plans, the server's markup, so a hydrating client
    // keeps the server's placeholder and refusal rather than replacing them.
    let planned (attrs: (string * string) list) (text: string) : RenderedElement =
        Html.div (Emit.attrs attrs @ [ prop.text text ])

    let renderPlaceholder () : RenderedElement =
        planned
            (RenderParity.customPlaceholderAttributes moduleId componentId)
            (RenderParity.customPlaceholderText moduleId componentId)

    let registryProbe =
        ctx.Runtime.TryGetCustomRendererInScope(ctx.Policy.Scope, moduleId, componentId)

    let registryHash = registryProbe |> Option.bind snd

    let outcome =
        CustomHash.classifyForRender ctx.Policy.CustomHashFloor contentHash registryHash

    // A DOM mount (Phase 2513) fails after this render, so its failure is
    // routed here, while the node id, the telemetry sink and the enclosing
    // boundary are known: it is reported as a render failure, and the node
    // shows the boundary's fallback when one encloses it, else the labelled
    // failure placeholder the per-node guard shows.
    let boundaryFallback =
        if ctx.InErrorBoundary then
            List.tryHead boundaryFallbacks
        else
            None

    let domMountRoute: Runtime.DomMountHost.Route =
        { Fail =
            fun message ->
                let source =
                    match boundaryFallback with
                    | Some _ -> RenderFailureSource.ErrorBoundary
                    | None -> RenderFailureSource.PerNodeGuard

                let corrId =
                    emitRenderFailureWithContext
                        ctx.TelemetrySink
                        ctx.SessionContext
                        parentNodeId
                        (nodeKindName kind)
                        message
                        source

                { View =
                    fun () ->
                        match boundaryFallback with
                        | Some fallback -> fallback message corrId
                        | None ->
                            Emit.plan (
                                ElementPlan.NodePlan.renderFailure parentNodeId (nodeKindName kind) message corrId
                            ) }
          Warn = ctx.Runtime.Warn }

    let routed (element: RenderedElement) : RenderedElement =
        if Runtime.DomMountHost.isHost element then
            Runtime.DomMountHost.withRoute domMountRoute element
        else
            element

    // Phase 2885 — a registered renderer's body is wrapped exactly when the
    // server wraps it (`RenderParity` decides for both): the node declares
    // exposed ids, or the body renders past an advisory mismatch. The
    // placeholder for an unregistered renderer is not a body, and is not.
    let wrapped (advisoryMismatch: bool) (body: RenderedElement) : RenderedElement =
        let exposed = customSpec.ExposedNodeIds |> Option.defaultValue []

        match RenderParity.customWrapperAttributes moduleId componentId exposed advisoryMismatch with
        | None -> body
        | Some attrs -> Html.div (Emit.attrs attrs @ [ prop.children [ body ] ])

    let dispatchToRenderer (advisoryMismatch: bool) : RenderedElement =
        match registryProbe with
        | Some(fn, _) -> wrapped advisoryMismatch (routed (fn props))
        | None ->
            match ctx.Runtime.TryRenderCustomInScope(ctx.Policy.Scope, moduleId, componentId, props) with
            | Some element -> wrapped advisoryMismatch (routed element)
            | None -> renderPlaceholder ()

    /// Refuse the node: warn, then route through `OnError` when the consumer
    /// supplied one, else the refusal element the server emits, so the
    /// failure stays visible rather than becoming a blank box.
    let refuse (verdict: CustomHashOutcome) (reason: string) : RenderedElement =
        ctx.Runtime.Warn(formatHashMismatchPayload moduleId componentId contentHash registryHash)

        match state.OnError with
        | Some onErr ->
            let payload: ErrorPayload =
                { Kind = ErrorKind.BindingResolution
                  Message = sprintf "Custom node %s.%s refused: %s" moduleId componentId reason
                  CorrelationId = correlationId (parentNodeId + "|custom-hash") }

            renderChild ctx (onErr payload)
        | None ->
            planned
                (RenderParity.customStrictRefusalAttributes moduleId componentId)
                (RenderParity.customStrictRefusalText moduleId componentId verdict)

    let renderedElement =
        match outcome with
        | CustomHashOutcome.Match
        | CustomHashOutcome.NoTreeHash -> dispatchToRenderer false
        | CustomHashOutcome.RegistryNoHash
        | CustomHashOutcome.MismatchAdvisory ->
            ctx.Runtime.Warn(formatHashMismatchPayload moduleId componentId contentHash registryHash)
            // Only a MISMATCH is marked: the server marks no registry-side
            // absence either, so the two tiers agree on both.
            dispatchToRenderer (outcome = CustomHashOutcome.MismatchAdvisory)
        | CustomHashOutcome.MismatchStrict ->
            // OnError-routing: synthesize a BindingResolution-shaped
            // payload (closest existing ErrorKind for a renderer-side
            // failure that didn't cross the wire).
            refuse outcome "the registered renderer's hash differs from the declared ContentHash"
        // Phase 2897 — an unregistered renderer is the placeholder whatever
        // the node declares, as on the server, which looks the renderer up
        // before it reaches a verdict: with no registered body there is
        // nothing to refuse, so neither the refusal element nor the `OnError`
        // slot is reached. The runtime's render-only `TryRenderCustomInScope`
        // is not consulted on this route either, so it runs no host code.
        | CustomHashOutcome.Unverifiable when Option.isNone registryProbe -> renderPlaceholder ()
        // Phase 783 — under an enforcing host floor, a hash that cannot be
        // verified is a refusal. Omitting the hash was the cheapest bypass:
        // `NoTreeHash` shared a branch with `Match` and rendered silently.
        | CustomHashOutcome.Unverifiable ->
            refuse
                outcome
                "the content hash could not be verified (the tree declared none, or the registry recorded none) and the host is enforcing"

    // Exposed-NodeIds post-mount DOM walk. Skip the syscall
    // entirely when the tree doesn't declare any (the common case) —
    // the generated `ExposedNodeIds: string list option` encodes the old
    // empty list as `None` (and a decoded `Some []` is the same no-op).
    match customSpec.ExposedNodeIds with
    | None
    | Some [] -> ()
    | Some exposedNodeIds -> scheduleExposedNodeIdsVerification parentNodeId exposedNodeIds ctx.Runtime

    renderedElement

type GuestPolicyResolution =
    { Granted: bool
      GuestRuntime: Runtime.IFuaranRuntime
      GuestDispatch: obj -> unit }

type PreparedGuestMount =
    { GuestNode: Node<obj>
      GuestKeys: Fuaran.UI.BindingWalk.ReactiveKeys
      RebuildScopedSources: unit -> BindingResolver.BindingSources
      GuestCtx: IRenderCtx<obj> }

let renderMount
    (resolvePolicy:
        string
            -> string list
            -> GuestChannel
            -> ChannelDirection
            -> Runtime.IFuaranRuntime
            -> (obj -> unit)
            -> GuestPolicyResolution)
    (prepareGuest:
        IRenderCtx<'Msg> -> string -> Node<obj> -> Runtime.IFuaranRuntime -> (obj -> unit) -> PreparedGuestMount)
    (ctx: IRenderCtx<'Msg>)
    (spec: MountSpec<'Msg>)
    : RenderedElement =
    let boundaryChild =
        match ctx.Runtime.TryLoadGuest spec.ScopeId, tryGetRenderGuestHook () with
        | Some guestTree, Some renderGuest ->
            let rawBubble (o: obj) =
                match spec.OnBubble with
                | Some onBubble -> runAction ctx (onBubble o)
                | None -> ()

            let declaredDirection = spec.Channel.Direction

            let clampedChannel =
                { spec.Channel with
                    Direction = ChannelDirection.OutOnly }

            let policy =
                resolvePolicy spec.ScopeId spec.Capabilities clampedChannel declaredDirection ctx.Runtime rawBubble

            if declaredDirection = ChannelDirection.TwoWay && not policy.Granted then
                ctx.Runtime.Warn(
                    sprintf
                        "[Fuaran] mount '%s' declared a TwoWay guest channel; downgraded to OutOnly. TwoWay is a host grant (GuestSeam.GrantTwoWay), not a wire-declared property."
                        spec.ScopeId
                )

            let prepared =
                prepareGuest ctx spec.ScopeId guestTree policy.GuestRuntime policy.GuestDispatch

            renderMountedGuest
                renderGuest
                spec.ScopeId
                prepared.GuestNode
                prepared.GuestKeys
                prepared.RebuildScopedSources
                prepared.GuestCtx
        | _ -> Emit.plan (ElementPlan.StructuralPlan.mountPlaceholder spec.ScopeId)

    Emit.plan (ElementPlan.StructuralPlan.mountBoundary spec.ScopeId (ElementPlan.Plan.Host boundaryChild))

let renderUnknownPlaceholder (kind: string) (required: string option) : RenderedElement =
    let label =
        match required with
        | Some p -> sprintf "needs %s" p
        | None -> sprintf "unknown kind %s" kind

    Html.div
        [ prop.className Css.Class.UnknownPlaceholder
          prop.custom ("data-fuaran-kind", kind)
          match required with
          | Some p -> prop.custom ("data-fuaran-requires", p)
          | None -> ()
          prop.text label ]
