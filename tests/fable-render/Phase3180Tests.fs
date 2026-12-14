module FableRender.Phase3180Tests

// ============================================================================
//  Phase 3180 (D81) — Fable client render parity & runtime behaviour on a
//  mounted DOM for Password fields (G4), bounded Box keyBindings (G6),
//  ScrollArea FollowEnd (G7), and FormFieldKind.Slider (G8).
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open FableRender.Dom
open FableRender.Expecto

[<Emit("$0.querySelector($1)")>]
let private querySelector (root: obj) (selector: string) : obj = jsNative

[<Emit("($0 != null && $0.hasAttribute($1))")>]
let private hasAttribute (el: obj) (name: string) : bool = jsNative

[<Emit("($0 != null ? $0.getAttribute($1) : null)")>]
let private getAttribute (el: obj) (name: string) : string = jsNative

[<Emit("($0 != null ? $0.value : '')")>]
let private propValue (el: obj) : string = jsNative

[<Emit("""(() => {
  const ev = new KeyboardEvent('keydown', { key: $1, bubbles: true, cancelable: true });
  $0.dispatchEvent(ev);
  return ev.defaultPrevented;
})()""")>]
let private dispatchKeyDown (target: obj) (key: string) : bool = jsNative

[<Emit("""(() => {
  let _top = $1;
  Object.defineProperty($0, 'scrollHeight', { configurable: true, get: () => $2 });
  Object.defineProperty($0, 'clientHeight', { configurable: true, get: () => $3 });
  Object.defineProperty($0, 'scrollTop', { configurable: true, get: () => _top, set: (v) => { _top = v; } });
})()""")>]
let private stubScrollMetrics (el: obj) (initialTop: float) (scrollHeight: float) (clientHeight: float) : unit =
    jsNative

[<Emit("($0 != null ? $0.scrollTop : -1)")>]
let private getScrollTop (el: obj) : float = jsNative

[<Emit("$0.scrollTop = $1; $0.dispatchEvent(new ($0.ownerDocument.defaultView.Event)('scroll', { bubbles: true }));")>]
let private scrollToAndFire (el: obj) (top: float) : unit = jsNative

let private renderFresh (node: Node<obj>) : RenderedElement =
    Render.render (Render.RenderContext.create BindingResolver.empty ignore node) node

let private renderWithRuntime
    (canDispatch: Runtime.ActionDescriptor -> bool)
    (onNotify: string -> unit)
    (node: Node<obj>)
    : RenderedElement =
    let fallback = Runtime.diagnostic

    let runtime =
        { new Runtime.IFuaranRuntime with
            member _.Call(ep, cb) = fallback.Call(ep, cb)
            member _.Notify(ch, _) = onNotify ch
            member _.Navigate(route) = fallback.Navigate(route)
            member _.SetState(k, v) = fallback.SetState(k, v)
            member _.InvokeAiTool(name, args) = fallback.InvokeAiTool(name, args)
            member _.WriteToClipboard(text) = fallback.WriteToClipboard(text)
            member _.ReadFileBody(f, enc, cb) = fallback.ReadFileBody(f, enc, cb)
            member _.Warn(msg) = fallback.Warn(msg)
            member _.LayoutObserver = None
            member _.TryRenderCustom(m, c, p) = None
            member _.TryGetCustomRenderer(m, c) = None
            member _.TryRenderCustomInScope(s, m, c, p) = None
            member _.TryGetCustomRendererInScope(s, m, c) = None
            member _.CanDispatch(desc) = canDispatch desc
            member _.TryLoadGuest(_) = None }

    let ctx =
        { Render.RenderContext.create BindingResolver.empty ignore node with
            Runtime = runtime }

    Render.render ctx node

let private mountAndCheck
    (renderFn: unit -> RenderedElement)
    (check: obj -> obj -> (RenderedElement -> unit) -> unit)
    : unit =
    let container = newContainer ()
    let root = createRoot container

    let rerender el =
        flushSync (fun () -> rootRender root el)

    try
        rerender (renderFn ())
        check root container rerender
    finally
        flushSync (fun () -> rootUnmount root)
        removeContainer container

let tests: Test =
    testList
        "Phase 3180 (D81)"
        [ testCase "G4 TextFormat.Password emits password input with autocomplete=off and spellcheck=false"
          <| fun () ->
              let tree =
                  Fuaran.form
                      "frm-pw"
                      { Defaults.form with
                          Fields =
                              [ { Defaults.formField with
                                    Id = "pw"
                                    Label = TextSource.Literal "Password"
                                    Kind =
                                        FormFieldKind.Text(
                                            Some(FieldValue.ofText (Binding.Static(Some "s3cr3t"))),
                                            None
                                        )
                                    Rule =
                                        Some
                                            { Generated.defaultFieldRule with
                                                Format = Some TextFormat.Password } }
                                { Defaults.formField with
                                    Id = "plain"
                                    Label = TextSource.Literal "Plain"
                                    Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Static(Some "ok"))), None) } ] }

              mountAndCheck (fun () -> renderFresh tree) (fun _ container _ ->
                  let pwEl = querySelector container "#pw"
                  let plainEl = querySelector container "#plain"
                  Expect.equal (getAttribute pwEl "type") "password" "password field uses type=password"
                  Expect.equal (getAttribute pwEl "autocomplete") "off" "password field disables autocomplete"
                  Expect.equal (getAttribute pwEl "spellcheck") "false" "password field disables spellcheck"
                  Expect.equal (getAttribute plainEl "type") "text" "plain text field unchanged"
                  Expect.isFalse (hasAttribute plainEl "autocomplete") "plain text omits autocomplete"
                  Expect.isFalse (hasAttribute plainEl "spellcheck") "plain text omits spellcheck")

          testCase
              "G6 Box.KeyBindings emits focusable container attributes, routes through CanDispatch, and ignores inputs except Escape"
          <| fun () ->
              let mutable allowed = true
              let seen = ResizeArray<string>()

              let tree =
                  Fuaran.section
                      "box-kb"
                      [ Fuaran.form
                            "inner-form"
                            { Defaults.form with
                                Fields =
                                    [ { Defaults.formField with
                                          Id = "q"
                                          Label = TextSource.Literal "Query"
                                          Kind = FormFieldKind.Text(None, None) } ] } ]
                  |> Fuaran.withKeyBindings
                      [ { Key = BoxKey.Enter
                          Action = Action.Notify("run-enter", JBool true) }
                        { Key = BoxKey.Escape
                          Action = Action.Notify("run-escape", JBool true) } ]

              let render () =
                  renderWithRuntime (fun _ -> allowed) seen.Add tree

              mountAndCheck render (fun _ container _ ->
                  let boxEl = querySelector container "section.fuaran-box-section"
                  let inputEl = querySelector container "#q"
                  Expect.equal (getAttribute boxEl "tabindex") "0" "keyBindings sets tabindex=0"

                  Expect.equal
                      (getAttribute boxEl "data-fuaran-key-bindings")
                      "Enter,Escape"
                      "keyBindings lists declared keys"

                  let preventedDirect = dispatchKeyDown boxEl "Enter"
                  Expect.isTrue preventedDirect "matching key calls preventDefault"
                  Expect.equal (Seq.toList seen) [ "run-enter" ] "Enter triggers Notify when CanDispatch=true"

                  // Input suppression for non-Escape keys:
                  let preventedInInput = dispatchKeyDown inputEl "Enter"
                  Expect.isFalse preventedInInput "Enter inside input does not hijack input control"
                  Expect.equal (Seq.toList seen) [ "run-enter" ] "Enter inside input did not fire Box action"

                  // Escape still triggers even from inside input:
                  let preventedEsc = dispatchKeyDown inputEl "Escape"
                  Expect.isTrue preventedEsc "Escape inside input still activates Box Escape binding"
                  Expect.equal (Seq.toList seen) [ "run-enter"; "run-escape" ] "Escape fired inside input"

                  // Gate default-deny check:
                  allowed <- false
                  let _ = dispatchKeyDown boxEl "Enter"

                  Expect.equal
                      (Seq.toList seen)
                      [ "run-enter"; "run-escape" ]
                      "CanDispatch=false prevents action execution")

          testCase "G7 ScrollArea.FollowEnd pins to bottom on update and respects user scroll-up"
          <| fun () ->
              let mkTree follow n =
                  Fuaran.scrollArea
                      "sa"
                      { Defaults.scrollArea with
                          FollowEnd = follow
                          Children = [ for i in 1..n -> Fuaran.markdown (sprintf "m-%d" i) (sprintf "Line %d" i) ] }

              mountAndCheck (fun () -> renderFresh (mkTree false 1)) (fun _ container _ ->
                  let saPlain = querySelector container ".fuaran-scrollarea"

                  Expect.isFalse
                      (hasAttribute saPlain "data-fuaran-follow-end")
                      "FollowEnd=false omits marker attribute")

              mountAndCheck (fun () -> renderFresh (mkTree true 1)) (fun _ container rerender ->
                  let sa = querySelector container ".fuaran-scrollarea"

                  Expect.equal
                      (getAttribute sa "data-fuaran-follow-end")
                      "true"
                      "FollowEnd=true emits marker attribute"

                  stubScrollMetrics sa 0.0 500.0 200.0
                  rerender (renderFresh (mkTree true 2))
                  Expect.equal (getScrollTop sa) 500.0 "initial/pinned update snaps scrollTop to scrollHeight"

                  // User scrolls away from bottom (> 24px):
                  scrollToAndFire sa 100.0
                  stubScrollMetrics sa 100.0 700.0 200.0
                  rerender (renderFresh (mkTree true 3))
                  Expect.equal (getScrollTop sa) 100.0 "unpinned user scroll position is preserved across updates"

                  // User returns within 24px of bottom (700 - 490 - 200 = 10 <= 24):
                  scrollToAndFire sa 490.0
                  stubScrollMetrics sa 490.0 800.0 200.0
                  rerender (renderFresh (mkTree true 4))
                  Expect.equal (getScrollTop sa) 800.0 "returning within threshold re-arms follow-end pinning")

          testCase "G8 FormFieldKind.Slider renders range input with ARIA bounds, unit, and clamped value"
          <| fun () ->
              let tree =
                  Fuaran.form
                      "frm-sl"
                      { Defaults.form with
                          Fields =
                              [ { Defaults.formField with
                                    Id = "gain"
                                    Label = TextSource.Literal "Gain"
                                    Kind =
                                        FormFieldKind.sliderDeclarative
                                            (Binding.Static(Some 150.0))
                                            0.0
                                            100.0
                                            (Some 5.0)
                                            (Some "dB") } ] }

              mountAndCheck (fun () -> renderFresh tree) (fun _ container _ ->
                  let sl = querySelector container "#gain"
                  Expect.equal (getAttribute sl "type") "range" "Slider emits type=range"
                  Expect.equal (getAttribute sl "class") "fuaran-field-slider" "Slider uses fuaran-field-slider class"
                  Expect.equal (getAttribute sl "min") "0" "min attribute present"
                  Expect.equal (getAttribute sl "max") "100" "max attribute present"
                  Expect.equal (getAttribute sl "step") "5" "step attribute present"
                  Expect.equal (propValue sl) "100" "out-of-range 150 clamps to max 100"
                  Expect.equal (getAttribute sl "aria-valuemin") "0" "aria-valuemin present"
                  Expect.equal (getAttribute sl "aria-valuemax") "100" "aria-valuemax present"
                  Expect.equal (getAttribute sl "aria-valuenow") "100" "aria-valuenow reflects clamped value"
                  Expect.equal (getAttribute sl "aria-valuetext") "100 dB" "aria-valuetext appends unit"
                  Expect.equal (getAttribute sl "data-fuaran-slider-unit") "dB" "data-fuaran-slider-unit emitted") ]
#endif
