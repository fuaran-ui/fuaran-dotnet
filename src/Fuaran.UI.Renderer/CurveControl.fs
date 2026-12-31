module Fuaran.UI.Renderer.CurveControl

// ============================================================================
//  Fuaran — the curve control's React component (Phase 2755)
//
//  Every judgement this control makes — the clamp that keeps the knot rule, the
//  keyboard model, the geometry, the drawn curve, the announcement — lives in
//  `Fuaran.UI.Renderer.CurveModel` (in `Fuaran.UI.Renderer.Core`), which the SSR
//  floor reads too. What is here is the mounting and the interaction: the knot
//  handles with the ARIA the model decided, the key handler that consults it,
//  the pointer drag, and the table of figures.
//
//  ── The pointer drag holds no React state ─────────────────────────────────
//  A press on a knot CAPTURES the pointer on that handle, so every move until
//  release is delivered to it; a move while captured reads the pointer in the
//  plot's own units and commits `CurveModel.moveTo`. The capture is the drag's
//  state, held by the browser, so the component needs no hook — the same reason
//  `RatingControl` is a plain function component.
//
//  ── The table is the other reading of the same value ──────────────────────
//  One row per knot, `x` and `y` as number inputs bounded by the scales. A
//  reader who cannot drag, or would rather type, edits the figures; each edit is
//  committed through the same clamp, so the table can no more break the knot
//  rule than the drag can.
// ============================================================================

#nowarn "3261"

open Fable.Core
open Fuaran.UI.Types
open Fuaran.UI.Renderer.ReactBinding

/// Everything the control needs, already resolved.
type CurveProps =
    {| fieldId: string
       className: string
       label: string
       method: CurveMethod
       xs: RangePair
       ys: RangePair
       knots: (float * float) list
       interactive: bool
       disabled: bool
       commit: (float * float) list -> unit |}

/// The pointer's position in the plot's drawing units, read from the handle's
/// owning `<svg>`.
[<Emit("(function(e,w,h){var t=e.currentTarget;var s=t.ownerSVGElement||t;var r=s.getBoundingClientRect();return [(e.clientX-r.left)/r.width*w,(e.clientY-r.top)/r.height*h];})($0,$1,$2)")>]
let private pointerInView (ev: obj) (w: float) (h: float) : float[] = jsNative

[<Emit("$0.currentTarget.setPointerCapture($0.pointerId)")>]
let private capture (ev: obj) : unit = jsNative

[<Emit("$0.currentTarget.hasPointerCapture($0.pointerId)")>]
let private isCaptured (ev: obj) : bool = jsNative

[<Emit("$0.preventDefault()")>]
let private preventDefault (ev: obj) : unit = jsNative

let private svgEl (tag: string) (props: IReactProperty list) : RenderedElement = ReactInterop.createElement tag props

let private knotHandle (props: CurveProps) (n: int) (k: int) (x: float, y: float) : RenderedElement =
    let px, py = CurveModel.toView props.xs props.ys (x, y)

    svgEl
        "circle"
        [ prop.key k
          prop.className "fuaran-curve-knot"
          prop.custom ("cx", px)
          prop.custom ("cy", py)
          prop.custom ("r", 6)
          if props.interactive then
              prop.custom ("role", "slider")
              prop.tabIndex 0
              prop.custom ("aria-label", CurveModel.knotLabel props.label k n)
              prop.custom ("aria-valuemin", props.ys.Min)
              prop.custom ("aria-valuemax", props.ys.Max)
              prop.custom ("aria-valuenow", y)
              prop.custom ("aria-valuetext", CurveModel.valueText (x, y))

              prop.onKeyDown (fun ev ->
                  match CurveModel.keyIntent props.xs props.ys props.knots k ev.key with
                  | Some next ->
                      // Only OUR keys are swallowed: Tab and the host's chords
                      // pass through.
                      ev.preventDefault ()

                      if next <> props.knots then
                          props.commit next
                  | None -> ())

              prop.custom (
                  "onPointerDown",
                  fun (ev: obj) ->
                      preventDefault ev
                      capture ev
              )

              prop.custom (
                  "onPointerMove",
                  fun (ev: obj) ->
                      if isCaptured ev then
                          let at = pointerInView ev CurveModel.width CurveModel.height
                          let target = CurveModel.fromView props.xs props.ys (at[0], at[1])
                          let next = CurveModel.moveTo props.xs props.ys props.knots k target

                          if next <> props.knots then
                              props.commit next
              ) ]

let private figureCell (props: CurveProps) (n: int) (k: int) (axis: string) (v: float) (scale: RangePair) =
    Html.td
        [ Html.input
              [ prop.className "fuaran-form-input fuaran-curve-figure"
                prop.type' "number"
                prop.custom ("min", scale.Min)
                prop.custom ("max", scale.Max)
                prop.custom ("step", "any")
                prop.custom ("aria-label", CurveModel.knotLabel props.label k n + ", " + axis)
                prop.custom ("data-fuaran-curve-knot", k)
                prop.custom ("data-fuaran-curve-axis", axis)
                prop.value (CurveModel.figure v)
                if props.disabled then
                    prop.disabled true
                elif props.interactive then
                    prop.onChange (fun (text: string) ->
                        // The prelude's invariant reader: Fable honours no
                        // NumberStyles or provider on `Double.TryParse`.
                        match Fuaran.UI.HostPrelude.LocalCodec.tryNumberText text with
                        | Some parsed ->
                            let x, y = List.item k props.knots
                            let target = if axis = "x" then (parsed, y) else (x, parsed)
                            let next = CurveModel.moveTo props.xs props.ys props.knots k target

                            if next <> props.knots then
                                props.commit next
                        | _ -> ())
                else
                    prop.custom ("readOnly", true) ] ]

let private renderCurve (props: CurveProps) : RenderedElement =
    let n = List.length props.knots

    Html.span
        [ prop.className (props.className + " fuaran-curve")
          prop.custom ("data-fuaran-field", props.fieldId)
          if props.disabled then
              prop.custom ("aria-disabled", "true")
          prop.children
              [ Html.span
                    [ prop.key "drawing"
                      prop.className "fuaran-curve-drawing"
                      prop.children
                          [ svgEl
                                "svg"
                                [ prop.className "fuaran-curve-plot"
                                  prop.custom (
                                      "viewBox",
                                      "0 0 "
                                      + CurveModel.figure CurveModel.width
                                      + " "
                                      + CurveModel.figure CurveModel.height
                                  )
                                  prop.custom ("role", "group")
                                  if props.label <> "" then
                                      prop.custom ("aria-label", props.label)
                                  prop.children (
                                      [ svgEl
                                            "rect"
                                            [ prop.key "frame"
                                              prop.className "fuaran-curve-frame"
                                              prop.custom ("x", CurveModel.pad)
                                              prop.custom ("y", CurveModel.pad)
                                              prop.custom ("width", CurveModel.width - 2.0 * CurveModel.pad)
                                              prop.custom ("height", CurveModel.height - 2.0 * CurveModel.pad) ]
                                        svgEl
                                            "path"
                                            [ prop.key "line"
                                              prop.className "fuaran-curve-line"
                                              prop.custom (
                                                  "d",
                                                  CurveModel.path props.method props.xs props.ys props.knots
                                              ) ] ]
                                      @ (props.knots |> List.mapi (knotHandle props n))
                                  ) ] ] ]
                Html.table
                    [ prop.key "table"
                      prop.className "fuaran-curve-table"
                      prop.children
                          [ Html.thead [ Html.tr [ Html.th [ Html.text "x" ]; Html.th [ Html.text "y" ] ] ]
                            Html.tbody
                                [ for k, (x, y) in List.indexed props.knots ->
                                      Html.tr
                                          [ prop.key k
                                            prop.children
                                                [ figureCell props n k "x" x props.xs
                                                  figureCell props n k "y" y props.ys ] ] ] ] ] ] ]

/// Mount the control. Invoked through `React.createElement` for
/// `ComboboxControl`'s reason — the composition-based renderer holds no hooks,
/// so a control is wrapped as a function component.
let curve (props: CurveProps) : RenderedElement =
    ReactInterop.createComponent renderCurve (box props)
