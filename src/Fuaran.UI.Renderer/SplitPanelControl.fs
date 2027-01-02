module Fuaran.UI.Renderer.SplitPanelControl

// ============================================================================
//  Fuaran — interactive resizable and collapsible SplitPanel control
//  (Phase 3342, D119)
//
//  Implements the client interactive upgrade for `SplitPanelSpec` when
//  `WeightStateKey` or `CollapsedStateKey` is declared (WIRE_FORMAT.md §3.6.55):
//
//   * Renders the identical DOM structure, classes, `role="separator"` ARIA
//     attributes, optional `.fuaran-split-collapse-toggle` sibling button, and
//     Strict-CSP pane flex sizing as `ElementPlan.LayoutPlan.splitPanel`.
//   * Pointer-capture drag on `.fuaran-split-divider` computes the horizontal
//     pointer ratio against the container's bounding rect, clamps it to
//     `[minWeight, maxWeight]`, and writes the finite float to `weightStateKey`.
//   * Keyboard handling on `role="separator"`: `ArrowLeft`/`ArrowDown` (-0.05),
//     `ArrowRight`/`ArrowUp` (+0.05), `Home` (`minWeight`), `End` (`maxWeight`),
//     and `Enter`/`Space` (toggle `collapsedStateKey`).
//   * Every state write routes through the caller's `onResize` / `onToggleCollapse`
//     callbacks (`runSynthesisedAction`, enforcing default-deny `CanDispatch`
//     and `StateKeyPolicy.isHostReserved` refusal).
// ============================================================================

#nowarn "3261"

open Fable.Core
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.ReactBinding

/// Keyboard resize step (5 percentage points, WIRE_FORMAT §3.6.55).
[<Literal>]
let KeyboardStep = 0.05

/// Pure clamp to `[minW, maxW]`.
let clampWeight (minW: float) (maxW: float) (value: float) : float =
    if System.Double.IsNaN value || System.Double.IsInfinity value then
        minW
    else
        max minW (min maxW value)

/// Pure horizontal pointer ratio clamped to `[minW, maxW]`. Returns `None`
/// when the container width is zero or non-finite.
let clampPointerRatio (clientX: float) (rectLeft: float) (rectWidth: float) (minW: float) (maxW: float) : float option =
    if
        System.Double.IsNaN clientX
        || System.Double.IsInfinity clientX
        || System.Double.IsNaN rectLeft
        || System.Double.IsInfinity rectLeft
        || System.Double.IsNaN rectWidth
        || System.Double.IsInfinity rectWidth
        || rectWidth <= 0.0
    then
        None
    else
        let raw = (clientX - rectLeft) / rectWidth
        let rounded = System.Math.Round(clampWeight minW maxW raw, 4)
        Some(clampWeight minW maxW rounded)

/// Pure keyboard resize outcome for a `role="separator"` key name.
let stepWeightForKey (key: string) (current: float) (minW: float) (maxW: float) : float option =
    match key with
    | "ArrowLeft"
    | "ArrowDown" -> Some(clampWeight minW maxW (System.Math.Round(current - KeyboardStep, 4)))
    | "ArrowRight"
    | "ArrowUp" -> Some(clampWeight minW maxW (System.Math.Round(current + KeyboardStep, 4)))
    | "Home" -> Some minW
    | "End" -> Some maxW
    | _ -> None

type SplitPanelProps =
    {| nodeId: string
       cspMode: Csp.CspMode
       resolved: ElementPlan.LayoutPlan.SplitPanelResolved
       hasWeightKey: bool
       hasCollapsedKey: bool
       leftChildren: RenderedElement list
       rightChildren: RenderedElement list
       onResize: float -> unit
       onToggleCollapse: unit -> unit |}

#if FABLE_COMPILER
[<Emit("(function(el,pid){try{if(el&&el.setPointerCapture)el.setPointerCapture(pid);}catch(_){}})($0,$1)")>]
let private trySetPointerCapture (el: obj) (pointerId: int) : unit = jsNative

[<Emit("(function(el,pid){try{if(el&&el.releasePointerCapture)el.releasePointerCapture(pid);}catch(_){}})($0,$1)")>]
let private tryReleasePointerCapture (el: obj) (pointerId: int) : unit = jsNative

[<Emit("$0.clientX")>]
let private pointerClientX (ev: obj) : float = jsNative

[<Emit("$0.pointerId")>]
let private pointerIdOf (ev: obj) : int = jsNative

[<Emit("$0.currentTarget")>]
let private eventCurrentTarget (ev: obj) : obj = jsNative

[<Emit("if($0&&$0.preventDefault)$0.preventDefault()")>]
let private preventEventDefault (ev: obj) : unit = jsNative

[<Emit("(function(el){if(!el||!el.getBoundingClientRect)return [0,0];var r=el.getBoundingClientRect();return [r.left,r.width];})($0)")>]
let private containerBounds (el: obj) : float[] = jsNative
#else
let private trySetPointerCapture (_el: obj) (_pointerId: int) : unit = ()
let private tryReleasePointerCapture (_el: obj) (_pointerId: int) : unit = ()
let private pointerClientX (_ev: obj) : float = 0.0
let private pointerIdOf (_ev: obj) : int = 0
let private eventCurrentTarget (_ev: obj) : obj = null
let private preventEventDefault (_ev: obj) : unit = ()
let private containerBounds (_el: obj) : float[] = [| 0.0; 0.0 |]
#endif

let private paneProps
    (cspMode: Csp.CspMode)
    (nodeId: string)
    (slot: string)
    (baseClass: string)
    (weight: float)
    (extraProps: IReactProperty list)
    (children: RenderedElement list)
    : IReactProperty list =
    let decls = Csp.Declarations.splitPane weight

    match cspMode with
    | Csp.CspMode.Strict _ ->
        let genCls = Csp.generatedClass nodeId slot decls

        [ prop.className (baseClass + " " + genCls)
          yield! extraProps
          prop.children children ]
    | Csp.CspMode.Permissive ->
        [ prop.className baseClass
          prop.style [ style.custom ("flex", sprintf "%f 1 0" weight) ]
          yield! extraProps
          prop.children children ]

let private renderSplitPanelComponent (props: SplitPanelProps) : RenderedElement =
    let containerRef = React.useElementRef ()
    let draggingRef = React.useRef false
    let r = props.resolved

    let applyPointer (ev: obj) =
        if props.hasWeightKey then
            match containerRef.current with
            | Some el ->
                let bounds = containerBounds (box el)

                if bounds.Length >= 2 then
                    match clampPointerRatio (pointerClientX ev) bounds[0] bounds[1] r.MinWeight r.MaxWeight with
                    | Some nextW -> props.onResize nextW
                    | None -> ()
            | None -> ()

    let onPointerDown (ev: obj) =
        if props.hasWeightKey then
            preventEventDefault ev
            draggingRef.current <- true
            trySetPointerCapture (eventCurrentTarget ev) (pointerIdOf ev)
            applyPointer ev

    let onPointerMove (ev: obj) =
        if draggingRef.current && props.hasWeightKey then
            preventEventDefault ev
            applyPointer ev

    let onPointerUp (ev: obj) =
        if draggingRef.current then
            draggingRef.current <- false
            tryReleasePointerCapture (eventCurrentTarget ev) (pointerIdOf ev)

    let onSeparatorKeyDown (ev: Browser.Types.KeyboardEvent) =
        if props.hasWeightKey then
            match stepWeightForKey ev.key r.EffectiveWeight r.MinWeight r.MaxWeight with
            | Some nextW ->
                ev.preventDefault ()
                props.onResize nextW
            | None ->
                if props.hasCollapsedKey && (ev.key = "Enter" || ev.key = " ") then
                    ev.preventDefault ()
                    props.onToggleCollapse ()
        elif props.hasCollapsedKey && (ev.key = "Enter" || ev.key = " ") then
            ev.preventDefault ()
            props.onToggleCollapse ()

    let outerClass =
        if r.Collapsed then
            Css.Class.LayoutSplitPanelInteractiveCollapsed
        else
            Css.Class.LayoutSplitPanelInteractive

    let leftClass =
        if r.Collapsed then
            Css.Class.SplitPaneLeftCollapsed
        else
            Css.Class.SplitPaneLeft

    let leftExtra =
        if r.Collapsed then
            [ prop.custom ("aria-hidden", "true") ]
        else
            []

    let leftPane =
        Html.div (paneProps props.cspMode props.nodeId "split-left" leftClass r.LeftWeight leftExtra props.leftChildren)

    let rightPane =
        Html.div (
            paneProps
                props.cspMode
                props.nodeId
                "split-right"
                Css.Class.SplitPaneRight
                r.RightWeight
                []
                props.rightChildren
        )

    let divider =
        Html.div
            [ prop.className Css.Class.SplitDivider
              prop.role "separator"
              prop.custom ("aria-orientation", "vertical")
              prop.custom ("aria-valuemin", string r.PctMin)
              prop.custom ("aria-valuemax", string r.PctMax)
              prop.custom ("aria-valuenow", string r.PctNow)
              prop.custom ("aria-label", "Resize panes")
              prop.tabIndex 0
              prop.custom ("onPointerDown", onPointerDown)
              prop.custom ("onPointerMove", onPointerMove)
              prop.custom ("onPointerUp", onPointerUp)
              prop.custom ("onPointerCancel", onPointerUp)
              prop.onKeyDown onSeparatorKeyDown ]

    let collapseToggle =
        if props.hasCollapsedKey then
            [ Html.button
                  [ prop.className Css.Class.SplitCollapseToggle
                    prop.type' "button"
                    prop.custom ("aria-expanded", if r.Collapsed then "false" else "true")
                    prop.custom ("aria-label", if r.Collapsed then "Expand pane" else "Collapse pane")
                    prop.onClick (fun _ -> props.onToggleCollapse ())
                    prop.text (if r.Collapsed then "\u25B8" else "\u25C2") ] ]
        else
            []

    Html.div
        [ prop.ref containerRef
          prop.className outerClass
          if r.Collapsed then
              prop.custom ("data-collapsed", "true")
          prop.children ([ leftPane; divider ] @ collapseToggle @ [ rightPane ]) ]

let render (props: SplitPanelProps) : RenderedElement =
    ReactInterop.createComponent (box renderSplitPanelComponent) (box props)
