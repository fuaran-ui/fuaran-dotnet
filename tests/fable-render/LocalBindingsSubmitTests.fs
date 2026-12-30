module FableRender.LocalBindingsSubmitTests

// ============================================================================
//  Phase 2859 — A local buffer flushed on submit commits once.
//
//  An input bound with `Binding.local` and `FlushOn = OnSubmit` keeps its text
//  in the renderer until its form is submitted, then commits once with the
//  current buffer value. The listener's lifetime is the input's: added once,
//  cleaned up on re-render and removed on unmount.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open FableRender.Dom
open FableRender.Expecto

[<Emit("$0.querySelector($1)")>]
let private querySelector (root: obj) (selector: string) : obj = jsNative

[<Emit("""(() => {
  const proto = Object.getPrototypeOf($0);
  Object.getOwnPropertyDescriptor(proto, 'value').set.call($0, $1);
  $0.dispatchEvent(new ($0.ownerDocument.defaultView.Event)('input', { bubbles: true }));
})()""")>]
let private typeInto (input: obj) (value: string) : unit = jsNative

[<Emit("$0.dispatchEvent(new ($0.ownerDocument.defaultView.Event)('submit', { bubbles: true, cancelable: true }))")>]
let private submitForm (form: obj) : unit = jsNative

[<Emit("""(() => {
  const evt = window.document.createEvent('CustomEvent');
  evt.initEvent($0, true, true);
  window.dispatchEvent(evt);
})()""")>]
let private dispatchWindowEvent (eventName: string) : unit = jsNative

let private textFormNode (fieldId: string) (flushOn: LocalFlushTrigger) : Node<string> =
    Fuaran.form
        "local-submit-form"
        { Defaults.form with
            Fields =
                [ { Defaults.formField with
                      Id = fieldId
                      Label = TextSource.Literal "Name"
                      Kind =
                          FormFieldKind.Text(
                              Some(
                                  FieldValue.ofText (
                                      binding.local
                                          (Binding.Static(Some ""))
                                          flushOn
                                          (fun v -> Action.dispatch ("commit:" + v))
                                          None
                                          Ok
                                  )
                              ),
                              None
                          ) } ]
            OnSubmit = Action.dispatch "submitted" }

let private numberFormNode (fieldId: string) (flushOn: LocalFlushTrigger) : Node<string> =
    Fuaran.form
        "local-submit-num-form"
        { Defaults.form with
            Fields =
                [ { Defaults.formField with
                      Id = fieldId
                      Label = TextSource.Literal "Amount"
                      Kind =
                          FormFieldKind.Number(
                              Some(
                                  FieldValue.ofNumber (
                                      binding.local
                                          (Binding.Static(Some 0.0))
                                          flushOn
                                          (fun n -> Action.dispatch ("commit:" + string n))
                                          (Some string)
                                          (fun s ->
                                              match System.Double.TryParse s with
                                              | true, n -> Ok n
                                              | false, _ -> Error "not a number")
                                  )
                              ),
                              None
                          ) } ]
            OnSubmit = Action.dispatch "submitted" }

let tests: Test =
    testList
        "Phase 2859 — local buffer flushed on submit commits once"
        [ testCase "OnSubmit local text input: three typed values and one submit commits once, of the last value"
          <| fun () ->
              let container = newContainer ()
              let root = createRoot container
              let dispatched = ResizeArray<string>()
              let node = textFormNode "p2859-text" LocalFlushTrigger.OnSubmit

              try
                  flushSync (fun () ->
                      rootRender
                          root
                          (Render.render (Render.RenderContext.create BindingResolver.empty dispatched.Add node) node))

                  let input = querySelector container "input#p2859-text"
                  let form = querySelector container "form"

                  flushSync (fun () -> typeInto input "a")
                  flushSync (fun () -> typeInto input "ab")
                  flushSync (fun () -> typeInto input "abc")
                  flushSync (fun () -> submitForm form)

                  let commits =
                      dispatched
                      |> Seq.filter (fun m -> m.StartsWith("commit:", System.StringComparison.Ordinal))
                      |> Seq.toList

                  Expect.equal commits.Length 1 (sprintf "expected 1 commit, observed %d: %A" commits.Length commits)
                  Expect.equal commits [ "commit:abc" ] "commits the last typed value"
                  Expect.equal (dispatched |> Seq.toList) [ "commit:abc"; "submitted" ] "commit precedes form OnSubmit"
              finally
                  flushSync (fun () -> rootUnmount root)
                  removeContainer container

          testCase "OnSubmit local number input: three typed values and one submit commits once, of the last value"
          <| fun () ->
              let container = newContainer ()
              let root = createRoot container
              let dispatched = ResizeArray<string>()
              let node = numberFormNode "p2859-num" LocalFlushTrigger.OnSubmit

              try
                  flushSync (fun () ->
                      rootRender
                          root
                          (Render.render (Render.RenderContext.create BindingResolver.empty dispatched.Add node) node))

                  let input = querySelector container "input#p2859-num"
                  let form = querySelector container "form"

                  flushSync (fun () -> typeInto input "1")
                  flushSync (fun () -> typeInto input "12")
                  flushSync (fun () -> typeInto input "123")
                  flushSync (fun () -> submitForm form)

                  let commits =
                      dispatched
                      |> Seq.filter (fun m -> m.StartsWith("commit:", System.StringComparison.Ordinal))
                      |> Seq.toList

                  Expect.equal commits.Length 1 (sprintf "expected 1 commit, observed %d: %A" commits.Length commits)
                  Expect.equal commits [ "commit:123" ] "commits the last typed number"
              finally
                  flushSync (fun () -> rootUnmount root)
                  removeContainer container

          testCase "an unmounted OnSubmit local input commits nothing when a form with the same field id submits"
          <| fun () ->
              let containerA = newContainer ()
              let rootA = createRoot containerA
              let dispatchedA = ResizeArray<string>()
              let nodeA = textFormNode "p2859-unmount-shared" LocalFlushTrigger.OnSubmit

              try
                  flushSync (fun () ->
                      rootRender
                          rootA
                          (Render.render
                              (Render.RenderContext.create BindingResolver.empty dispatchedA.Add nodeA)
                              nodeA))

                  let inputA = querySelector containerA "input#p2859-unmount-shared"
                  flushSync (fun () -> typeInto inputA "a")
                  flushSync (fun () -> typeInto inputA "ab")
                  flushSync (fun () -> typeInto inputA "abc")
              finally
                  flushSync (fun () -> rootUnmount rootA)
                  removeContainer containerA

              let containerB = newContainer ()
              let rootB = createRoot containerB
              let dispatchedB = ResizeArray<string>()
              let nodeB = textFormNode "p2859-unmount-shared" LocalFlushTrigger.OnSubmit

              try
                  flushSync (fun () ->
                      rootRender
                          rootB
                          (Render.render
                              (Render.RenderContext.create BindingResolver.empty dispatchedB.Add nodeB)
                              nodeB))

                  let inputB = querySelector containerB "input#p2859-unmount-shared"
                  let formB = querySelector containerB "form"
                  flushSync (fun () -> typeInto inputB "fresh")
                  flushSync (fun () -> submitForm formB)

                  Expect.equal
                      (dispatchedA |> Seq.toList)
                      []
                      (sprintf "unmounted input must commit nothing, observed %A" (dispatchedA |> Seq.toList))

                  Expect.equal (dispatchedB |> Seq.toList) [ "commit:fresh"; "submitted" ] "mounted input commits once"
              finally
                  flushSync (fun () -> rootUnmount rootB)
                  removeContainer containerB

          testCase "an unmounted OnCommitAction local input commits nothing"
          <| fun () ->
              let container = newContainer ()
              let root = createRoot container
              let dispatched = ResizeArray<string>()
              let node = textFormNode "p2859-commit-action" LocalFlushTrigger.OnCommitAction

              try
                  flushSync (fun () ->
                      rootRender
                          root
                          (Render.render (Render.RenderContext.create BindingResolver.empty dispatched.Add node) node))

                  let input = querySelector container "input#p2859-commit-action"
                  flushSync (fun () -> typeInto input "a")
                  flushSync (fun () -> typeInto input "ab")
                  flushSync (fun () -> typeInto input "abc")
              finally
                  flushSync (fun () -> rootUnmount root)
                  removeContainer container

              dispatchWindowEvent "fuaran-commit-local-p2859-commit-action"

              Expect.equal
                  (dispatched |> Seq.toList)
                  []
                  (sprintf "unmounted OnCommitAction input must commit nothing, observed %A" (dispatched |> Seq.toList)) ]
#endif
