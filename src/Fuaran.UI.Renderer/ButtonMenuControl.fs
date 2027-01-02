module Fuaran.UI.Renderer.ButtonMenuControl

// ============================================================================
//  Fuaran — WAI-ARIA action-menu button and split-button control (Phase 3341, D118)
//
//  Implements the client interactive upgrade for `ButtonSpec` when `Menu` is
//  non-empty (WIRE_FORMAT.md §3.6.54):
//
//   * Pure action-menu button (`hasPrimary = false`): single trigger `<button>`
//     with `aria-haspopup="menu"`, `aria-expanded`, and `aria-controls`, plus a
//     trailing chevron, opening a `role="menu"` popup of `role="menuitem"` buttons.
//   * Split button (`hasPrimary = true`): `role="group"` container pairing the
//     primary action `<button>` with a dedicated chevron menu trigger `<button>`
//     (`aria-label="More actions for <label>"`).
//   * Roving keyboard interaction: `ArrowDown`, `ArrowUp`, `Home`, and `End`
//     move focus across enabled menu items (wrapping at both ends); `Escape`
//     closes the menu and returns focus to the trigger button; `Tab` closes the
//     menu without trapping focus; outside `pointerdown` dismisses cleanly.
//   * Every item activation routes through the caller's `activate` callback
//     (`runAction`, enforcing default-deny `CanDispatch`), and disabled buttons
//     or disabled individual items (`disabled` + `aria-disabled="true"`) refuse
//     activation.
// ============================================================================

#nowarn "3261"

open Fable.Core
open Fuaran.UI.Renderer.ReactBinding
open Fuaran.UI.Types

type ButtonMenuItemView =
    {| label: string
       icon: string option
       disabled: bool
       className: string
       commitFieldId: string option
       activate: unit -> unit |}

type ButtonMenuProps =
    {| nodeId: string
       label: string
       icon: string option
       tooltip: string option
       disabled: bool
       variantClass: string
       primaryUnwired: bool
       triggerUnwired: bool
       hasPrimary: bool
       primaryCommitFieldId: string option
       activatePrimary: unit -> unit
       semanticAttrs: (string * string) list
       items: ButtonMenuItemView list |}

#if FABLE_COMPILER
[<Emit("""(function(container, index){
  try {
    if (!container || index < 0) return;
    var target = container.querySelector('[data-menu-index="' + String(index) + '"]');
    if (target && typeof target.focus === 'function') target.focus();
  } catch (_) {}
})($0, $1)""")>]
let private focusMenuItemDom (container: obj) (index: int) : unit = jsNative

[<Emit("""(function(el){
  try {
    if (el && typeof el.focus === 'function') el.focus();
  } catch (_) {}
})($0)""")>]
let private focusElementDom (el: obj) : unit = jsNative

[<Emit("""(function(rootEl, onOutside, onEscape){
  if (typeof document === 'undefined') return function(){};
  var onPointerDown = function(e){
    var t = e.target;
    if (rootEl && rootEl.contains && rootEl.contains(t)) return;
    onOutside();
  };
  var onKeyDown = function(e){
    if (e.key === 'Escape' || e.key === 'Esc') {
      e.preventDefault();
      onEscape();
    }
  };
  document.addEventListener('pointerdown', onPointerDown);
  document.addEventListener('keydown', onKeyDown);
  return function(){
    document.removeEventListener('pointerdown', onPointerDown);
    document.removeEventListener('keydown', onKeyDown);
  };
})($0, $1, $2)""")>]
let private attachMenuDismiss (rootEl: obj) (onOutside: unit -> unit) (onEscape: unit -> unit) : unit -> unit = jsNative
#else
let private focusMenuItemDom (_container: obj) (_index: int) : unit = ()
let private focusElementDom (_el: obj) : unit = ()

let private attachMenuDismiss (_rootEl: obj) (_onOutside: unit -> unit) (_onEscape: unit -> unit) : unit -> unit = id
#endif

let private firstEnabledIndex (disabledAll: bool) (items: ButtonMenuItemView list) : int =
    if disabledAll || List.isEmpty items then
        -1
    else
        match items |> List.tryFindIndex (fun item -> not item.disabled) with
        | Some idx -> idx
        | None -> 0

let private lastEnabledIndex (disabledAll: bool) (items: ButtonMenuItemView list) : int =
    if disabledAll || List.isEmpty items then
        -1
    else
        let arr = Array.ofList items
        let mutable found = -1

        for i = arr.Length - 1 downto 0 do
            if found < 0 && not arr[i].disabled then
                found <- i

        if found >= 0 then found else arr.Length - 1

let private stepEnabledIndex (disabledAll: bool) (items: ButtonMenuItemView list) (current: int) (delta: int) : int =
    if disabledAll || List.isEmpty items then
        -1
    else
        let arr = Array.ofList items
        let n = arr.Length

        let start =
            if current < 0 || current >= n then
                (if delta >= 0 then -1 else 0)
            else
                current

        let mutable step = 1
        let mutable chosen = -1

        while step <= n && chosen < 0 do
            let idx = (((start + delta * step) % n) + n) % n

            if not arr[idx].disabled then
                chosen <- idx

            step <- step + 1

        if chosen >= 0 then
            chosen
        else
            (((start + delta) % n) + n) % n

let private renderIconAndText (iconOpt: string option) (label: string) : RenderedElement list =
    match iconOpt with
    | Some icon ->
        [ Html.span
              [ prop.className ("fuaran-icon " + Css.Class.ButtonIcon)
                prop.custom ("data-icon", icon)
                prop.custom ("aria-hidden", "true") ]
          Html.text label ]
    | None -> [ Html.text label ]

let private renderButtonMenu (props: ButtonMenuProps) : RenderedElement =
    let isOpen, setOpen = React.useState false
    let activeIndex, setActiveIndex = React.useState -1
    let rootRef = React.useElementRef ()
    let triggerRef = React.useElementRef ()
    let menuRef = React.useElementRef ()

    let baseId = if props.nodeId = "" then "button" else props.nodeId
    let menuId = baseId + "-menu"

    let closeOnly () =
        setOpen false
        setActiveIndex -1

    let closeAndFocusTrigger () =
        setOpen false
        setActiveIndex -1

        match triggerRef.current with
        | Some el -> focusElementDom el
        | None -> ()

    let noTeardown: unit -> unit = id

    React.useEffect (
        (fun () ->
            if isOpen && activeIndex >= 0 then
                match menuRef.current with
                | Some el -> focusMenuItemDom el activeIndex
                | None -> ()

            noTeardown),
        [| box isOpen; box activeIndex |]
    )

    React.useEffect (
        (fun () ->
            if not isOpen then
                noTeardown
            else
                match rootRef.current with
                | Some el -> attachMenuDismiss el closeOnly closeAndFocusTrigger
                | None -> noTeardown),
        [| box isOpen |]
    )

    let openAt (idx: int) =
        if not props.disabled && not (List.isEmpty props.items) then
            setOpen true
            setActiveIndex idx

    let onTriggerKeyDown (e: Browser.Types.KeyboardEvent) =
        if not props.disabled then
            match e.key with
            | "ArrowDown" ->
                e.preventDefault ()
                openAt (firstEnabledIndex props.disabled props.items)
            | "ArrowUp" ->
                e.preventDefault ()
                openAt (lastEnabledIndex props.disabled props.items)
            | "Escape" when isOpen ->
                e.preventDefault ()
                e.stopPropagation ()
                closeAndFocusTrigger ()
            | _ -> ()

    let onMenuKeyDown (e: Browser.Types.KeyboardEvent) =
        if not props.disabled && isOpen then
            match e.key with
            | "ArrowDown" ->
                e.preventDefault ()
                setActiveIndex (stepEnabledIndex props.disabled props.items activeIndex 1)
            | "ArrowUp" ->
                e.preventDefault ()
                setActiveIndex (stepEnabledIndex props.disabled props.items activeIndex -1)
            | "Home" ->
                e.preventDefault ()
                setActiveIndex (firstEnabledIndex props.disabled props.items)
            | "End" ->
                e.preventDefault ()
                setActiveIndex (lastEnabledIndex props.disabled props.items)
            | "Escape" ->
                e.preventDefault ()
                e.stopPropagation ()
                closeAndFocusTrigger ()
            | "Tab" -> closeOnly ()
            | _ -> ()

    let chevron =
        Html.span
            [ prop.className Css.Class.ButtonMenuChevron
              prop.custom ("aria-hidden", "true")
              prop.text "\u25BE" ]

    let menuList =
        Html.div
            [ prop.ref menuRef
              prop.className Css.Class.ButtonMenuList
              prop.id menuId
              prop.role "menu"
              prop.hidden (not isOpen)
              prop.onKeyDown onMenuKeyDown
              prop.children
                  [ for i, item in List.indexed props.items ->
                        let itemDisabled = props.disabled || item.disabled

                        Html.button
                            [ prop.key (string i)
                              prop.className item.className
                              prop.type' "button"
                              prop.role "menuitem"
                              prop.custom ("data-menu-index", string i)
                              prop.tabIndex (if isOpen && i = activeIndex then 0 else -1)
                              match item.commitFieldId with
                              | Some fid -> prop.custom ("data-fuaran-commit", fid)
                              | None -> ()
                              if itemDisabled then
                                  prop.custom ("aria-disabled", "true")
                                  prop.disabled true
                              prop.onClick (fun e ->
                                  e.stopPropagation ()

                                  if not itemDisabled then
                                      closeAndFocusTrigger ()
                                      item.activate ())
                              prop.children (renderIconAndText item.icon item.label) ] ] ]

    let triggerBaseClass =
        if props.triggerUnwired then
            Css.buttonUnwired props.variantClass
        else
            Css.button props.variantClass

    let unwiredTitle =
        "This action routes through the IFuaranRuntime substrate (Action.Call/Notify/Navigate/SetState/AiTool)."

    if not props.hasPrimary then
        let containerClass =
            if props.disabled then
                Css.Class.ButtonMenu + " " + Css.Class.ButtonMenuDisabled
            else
                Css.Class.ButtonMenu

        let triggerTitle =
            match props.tooltip with
            | Some t -> Some t
            | None when props.triggerUnwired -> Some unwiredTitle
            | None -> None

        let triggerBtn =
            Html.button
                [ prop.ref triggerRef
                  prop.className (triggerBaseClass + " " + Css.Class.ButtonMenuTrigger)
                  prop.type' "button"
                  prop.custom ("aria-haspopup", "menu")
                  prop.ariaExpanded isOpen
                  prop.custom ("aria-controls", menuId)
                  match triggerTitle with
                  | Some t -> prop.custom ("title", t)
                  | None -> ()
                  for k, v in props.semanticAttrs do
                      prop.custom (k, v)
                  if props.disabled then
                      prop.disabled true
                  prop.onKeyDown onTriggerKeyDown
                  prop.onClick (fun _ ->
                      if not props.disabled then
                          if isOpen then
                              closeOnly ()
                          else
                              openAt (firstEnabledIndex props.disabled props.items))
                  prop.children (renderIconAndText props.icon props.label @ [ chevron ]) ]

        Html.div
            [ prop.ref rootRef
              prop.className containerClass
              if props.disabled then
                  prop.custom ("aria-disabled", "true")
              prop.children [ triggerBtn; menuList ] ]
    else
        let splitClass =
            if props.disabled then
                Css.Class.ButtonSplit + " " + Css.Class.ButtonMenuDisabled
            else
                Css.Class.ButtonSplit

        let primaryBaseClass =
            if props.primaryUnwired then
                Css.buttonUnwired props.variantClass
            else
                Css.button props.variantClass

        let primaryTitle =
            match props.tooltip with
            | Some t -> Some t
            | None when props.primaryUnwired -> Some unwiredTitle
            | None -> None

        let primaryBtn =
            Html.button
                [ prop.className (primaryBaseClass + " " + Css.Class.ButtonSplitPrimary)
                  prop.type' "button"
                  match primaryTitle with
                  | Some t -> prop.custom ("title", t)
                  | None -> ()
                  match props.primaryCommitFieldId with
                  | Some fid -> prop.custom ("data-fuaran-commit", fid)
                  | None -> ()
                  for k, v in props.semanticAttrs do
                      prop.custom (k, v)
                  if props.disabled then
                      prop.disabled true
                  prop.onClick (fun _ ->
                      if not props.disabled then
                          closeOnly ()
                          props.activatePrimary ())
                  prop.children (renderIconAndText props.icon props.label) ]

        let moreLabel =
            if props.label.Trim() = "" then
                "More actions"
            else
                "More actions for " + props.label

        let chevronTrigger =
            Html.button
                [ prop.ref triggerRef
                  prop.className (
                      triggerBaseClass
                      + " "
                      + Css.Class.ButtonMenuTrigger
                      + " "
                      + Css.Class.ButtonSplitTrigger
                  )
                  prop.type' "button"
                  prop.custom ("aria-label", moreLabel)
                  prop.custom ("aria-haspopup", "menu")
                  prop.ariaExpanded isOpen
                  prop.custom ("aria-controls", menuId)
                  match (if props.triggerUnwired then Some unwiredTitle else None) with
                  | Some t -> prop.custom ("title", t)
                  | None -> ()
                  if props.disabled then
                      prop.disabled true
                  prop.onKeyDown onTriggerKeyDown
                  prop.onClick (fun _ ->
                      if not props.disabled then
                          if isOpen then
                              closeOnly ()
                          else
                              openAt (firstEnabledIndex props.disabled props.items))
                  prop.children [ chevron ] ]

        let menuWrap =
            Html.div
                [ prop.className Css.Class.ButtonMenu
                  if props.disabled then
                      prop.custom ("aria-disabled", "true")
                  prop.children [ chevronTrigger; menuList ] ]

        Html.div
            [ prop.ref rootRef
              prop.className splitClass
              prop.role "group"
              if props.disabled then
                  prop.custom ("aria-disabled", "true")
              prop.children [ primaryBtn; menuWrap ] ]

let buttonMenu (props: ButtonMenuProps) : RenderedElement =
    ReactInterop.createComponent (box renderButtonMenu) (box props)

let renderFromSpec<'Msg>
    (sources: BindingResolver.BindingSources)
    (runAction: Action<'Msg> -> unit)
    (containsUnwired: Action<'Msg> -> bool)
    (nodeId: string)
    (variantClass: string)
    (spec: Fuaran.UI.Types.ButtonSpec<'Msg>)
    (semanticAttrs: (string * string) list)
    : RenderedElement =
    let isDisabled =
        spec.Disabled
        |> Option.bind (BindingResolver.tryResolve sources)
        |> Option.defaultValue false

    buttonMenu
        {| nodeId = nodeId
           label = BindingResolver.resolveTextSource sources spec.Label
           icon = spec.Icon
           tooltip = spec.Tooltip |> Option.map (BindingResolver.resolveTextSource sources)
           disabled = isDisabled
           variantClass = variantClass
           primaryUnwired = spec.OnClick |> Option.exists containsUnwired
           triggerUnwired = spec.Menu |> List.exists (fun m -> containsUnwired m.Action)
           hasPrimary = spec.OnClick.IsSome
           primaryCommitFieldId =
            match spec.OnClick with
            | Some(Fuaran.UI.Types.Action.CommitLocal fid) -> Some fid
            | _ -> None
           activatePrimary = (fun () -> spec.OnClick |> Option.iter runAction)
           semanticAttrs = semanticAttrs
           items =
            [ for item in spec.Menu ->
                  {| label = BindingResolver.resolveTextSource sources item.Label
                     icon = item.Icon
                     disabled = item.Disabled
                     className = Css.buttonMenuItem (Css.menuItemToneSuffix item.Tone)
                     commitFieldId =
                      match item.Action with
                      | Fuaran.UI.Types.Action.CommitLocal fid -> Some fid
                      | _ -> None
                     activate = (fun () -> runAction item.Action) |} ] |}
