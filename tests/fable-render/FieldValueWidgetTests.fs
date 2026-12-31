module FableRender.FieldValueWidgetTests

// ============================================================================
//  The client renderer's own field-value reads over a State key holding a wire
//  value.
//
//  A declarative field's seed and an `Action.SetState` write store a `JVal`
//  under the key; the client's own edit stores the raw payload. The shared
//  control plans read the key through `BindingResolver.resolveFieldValue`
//  (Fable law 24); the widgets this renderer draws itself (the `Binding.Local`
//  buffers, the combobox, the rating, the tokens, the segmented keyboard walk,
//  and the range and date-range pair handlers, in a form and as a filter chip)
//  read it here. Each case runs over a stored `JVal` and over the raw payload,
//  and both must show the same value.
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

[<Emit("Array.from($0.querySelectorAll($1))")>]
let private querySelectorAll (root: obj) (selector: string) : obj array = jsNative

[<Emit("($0 != null ? $0.getAttribute($1) : null)")>]
let private getAttribute (el: obj) (name: string) : string = jsNative

[<Emit("($0 != null ? $0.value : null)")>]
let private valueOf (el: obj) : string = jsNative

[<Emit("$0.textContent")>]
let private text (el: obj) : string = jsNative

/// Type `value` into `input` as a reader does: through the native setter React's value tracker watches, then the
/// `input` event React's `onChange` listens for.
[<Emit("""(() => {
  const proto = Object.getPrototypeOf($0);
  Object.getOwnPropertyDescriptor(proto, 'value').set.call($0, $1);
  $0.dispatchEvent(new ($0.ownerDocument.defaultView.Event)('input', { bubbles: true }));
})()""")>]
let private typeInto (input: obj) (value: string) : unit = jsNative

[<Emit("$0.dispatchEvent(new ($0.ownerDocument.defaultView.KeyboardEvent)('keydown', { key: $1, bubbles: true, cancelable: true }))")>]
let private keyDown (target: obj) (key: string) : unit = jsNative

let private key = "fv-widget"

let private sources (stored: obj) : BindingResolver.BindingSources =
    { BindingResolver.empty with
        State = Map.ofList [ key, stored ] }

let private options: Binding<SelectOption list> =
    Binding.Static(
        Some
            [ { Value = "a"
                Label = TextSource.Literal "Ay" }
              { Value = "b"
                Label = TextSource.Literal "Bee" }
              { Value = "c"
                Label = TextSource.Literal "Cee" } ]
    )

let private formOf (kind: FormFieldKind<obj>) : Node<obj> =
    Fuaran.form
        "fv-form"
        { Defaults.form with
            Fields =
                [ { Defaults.formField with
                      Id = "fv-field"
                      Label = TextSource.Literal "Field"
                      Kind = kind } ] }

let private filterOf (kind: FormFieldKind<obj>) : Node<obj> =
    Fuaran.filters
        "fv-filters"
        [ { Defaults.filter with
              Kind = kind
              Label = TextSource.Literal "Chip"
              Name = "fv-chip" } ]

/// Mount `node` over `stored` under the key, run `body` on the container with every message dispatched so far, and
/// take the page down again.
let private mounted (stored: obj) (node: Node<obj>) (body: obj -> ResizeArray<obj> -> unit) =
    let container = newContainer ()
    let root = createRoot container
    let dispatched = ResizeArray<obj>()

    try
        flushSync (fun () ->
            rootRender root (Render.render (Render.RenderContext.create (sources stored) dispatched.Add node) node))

        body container dispatched
    finally
        flushSync (fun () -> rootUnmount root)
        removeContainer container

/// The same claim over the wire value and over the raw payload.
let private bothStored (name: string) (wire: JVal) (raw: obj) (claim: obj -> unit) : Test list =
    [ testCase (name + ", over a stored JVal") <| fun () -> claim (box wire)
      testCase (name + ", over a stored raw value") <| fun () -> claim raw ]

let private comboboxShows (node: Node<obj>) (stored: obj) =
    mounted stored node (fun c _ ->
        Expect.equal (valueOf (querySelector c "input")) "Bee" "the combobox shows the stored choice's label")

let private ratingShows (node: Node<obj>) (stored: obj) =
    mounted stored node (fun c _ ->
        Expect.equal
            (getAttribute (querySelector c "[aria-valuenow]") "aria-valuenow")
            "3"
            "the rating announces the stored score")

let private tokensShow (node: Node<obj>) (stored: obj) =
    mounted stored node (fun c _ ->
        let labels =
            querySelectorAll c ".fuaran-tokens-chip-label" |> Array.map text |> List.ofArray

        Expect.equal labels [ "a"; "b" ] "the token field shows the stored tokens")

/// Change the low end of a range pair; the handler must receive the stored high end unchanged.
let private rangeKeepsMax (node: Node<obj>) (stored: obj) =
    mounted stored node (fun c dispatched ->
        flushSync (fun () -> typeInto (querySelectorAll c "input").[0] "2")

        Expect.equal
            (List.ofSeq dispatched |> List.map unbox<float * float>)
            [ 2.0, 9.0 ]
            "the low end moved and the stored high end was kept")

let private dateRangeKeepsTo (node: Node<obj>) (stored: obj) =
    mounted stored node (fun c dispatched ->
        flushSync (fun () -> typeInto (querySelectorAll c "input").[0] "2026-01-05")

        Expect.equal
            (List.ofSeq dispatched |> List.map unbox<string * string>)
            [ "2026-01-05", "2026-02-01" ]
            "the start moved and the stored end was kept")

let private storedRange: JVal = FieldValue.encodeRange { Min = 1.0; Max = 9.0 }

let private storedDateRange: JVal =
    FieldValue.encodeDateRange
        { From = "2026-01-01"
          To = "2026-02-01" }

let private onRange: JVal -> Action<obj> =
    FieldChange.ofRange (fun (mn, mx) -> Action.dispatch (box (mn, mx)))

let private onDateRange: JVal -> Action<obj> =
    FieldChange.ofDateRange (fun (f, t) -> Action.dispatch (box (f, t)))

let private state<'T> () : Binding<'T> = Binding.State(key, None)

let tests =
    testList
        "The client widgets' field-value reads over a stored JVal"
        (List.concat
            [ bothStored "a form combobox" (JStr "b") (box "b") (fun stored ->
                  comboboxShows (formOf (FormFieldKind.comboboxDeclarative options (state ()) false)) stored)

              bothStored "a form rating" (JFloat 3.0) (box 3.0) (fun stored ->
                  ratingShows (formOf (FormFieldKind.ratingDeclarative (state ()) 5 false)) stored)

              bothStored "a form token field" (JArr [ JStr "a"; JStr "b" ]) (box [ "a"; "b" ]) (fun stored ->
                  tokensShow (formOf (FormFieldKind.tokensDeclarative (state ()) None true)) stored)

              bothStored
                  "a form range's low-end change"
                  storedRange
                  (box ({ Min = 1.0; Max = 9.0 }: RangePair))
                  (fun stored ->
                      rangeKeepsMax
                          (formOf (
                              FormFieldKind.Range(Some(FieldValue.ofRange (state ())), Some onRange, None, None, None)
                          ))
                          stored)

              bothStored
                  "a form date range's start change"
                  storedDateRange
                  (box (
                      { From = "2026-01-01"
                        To = "2026-02-01" }
                      : DateTimeRangePair
                  ))
                  (fun stored ->
                      dateRangeKeepsTo
                          (formOf (
                              FormFieldKind.dateTimeRangeControl (
                                  state (),
                                  DateTimeVariant.Date,
                                  fun (f, t) -> Action.dispatch (box (f, t))
                              )
                          ))
                          stored)

              bothStored "a form segmented choice's arrow key" (JStr "b") (box "b") (fun stored ->
                  let node =
                      formOf (
                          FormFieldKind.segmentedChoice
                              options
                              (state ())
                              (fun chosen -> Action.dispatch (box chosen))
                              Orientation.Horizontal
                      )

                  mounted stored node (fun c dispatched ->
                      flushSync (fun () -> keyDown (querySelector c "[role=\"radiogroup\"]") "ArrowRight")

                      Expect.equal
                          (List.ofSeq dispatched |> List.map unbox<string option>)
                          [ Some "c" ]
                          "the walk starts from the stored choice"))

              bothStored "a local text buffer's first value" (JStr "seeded") (box "seeded") (fun stored ->
                  let node =
                      formOf (
                          FormFieldKind.Text(
                              Some(
                                  FieldValue.ofText (
                                      binding.local
                                          (state ())
                                          LocalFlushTrigger.OnBlur
                                          (fun _ -> Action.Chain [])
                                          None
                                          (fun s -> Ok s)
                                  )
                              ),
                              None
                          )
                      )

                  mounted stored node (fun c _ ->
                      Expect.equal (valueOf (querySelector c "input")) "seeded" "the buffer starts at the stored text"))

              bothStored "a local number buffer's first value" (JFloat 42.5) (box 42.5) (fun stored ->
                  let node =
                      formOf (
                          FormFieldKind.Number(
                              Some(
                                  FieldValue.ofNumber (
                                      binding.local
                                          (state ())
                                          LocalFlushTrigger.OnBlur
                                          (fun _ -> Action.Chain [])
                                          (Some string)
                                          (fun s -> Ok(float s))
                                  )
                              ),
                              None
                          )
                      )

                  mounted stored node (fun c _ ->
                      Expect.equal (valueOf (querySelector c "input")) "42.5" "the buffer starts at the stored number"))

              bothStored "a combobox filter chip" (JStr "b") (box "b") (fun stored ->
                  comboboxShows (filterOf (FormFieldKind.comboboxDeclarative options (state ()) false)) stored)

              bothStored "a combobox form field holding a number (Phase 2397)" (JInt 42) (box 42) (fun stored ->
                  let node = formOf (FormFieldKind.comboboxDeclarative options (state ()) true)

                  mounted stored node (fun c _ ->
                      Expect.equal
                          (valueOf (querySelector c "input"))
                          "42"
                          "the combobox displays the numeric state as text without throwing"))

              bothStored "a combobox filter chip holding a float (Phase 2397)" (JFloat 42.5) (box 42.5) (fun stored ->
                  let node = filterOf (FormFieldKind.comboboxDeclarative options (state ()) true)

                  mounted stored node (fun c _ ->
                      Expect.equal
                          (valueOf (querySelector c "input"))
                          "42.5"
                          "the filter combobox displays the float state as text without throwing"))

              [ testCase "a combobox form field holding a composite shows empty (Phase 2397)"
                <| fun () ->
                    let node = formOf (FormFieldKind.comboboxDeclarative options (state ()) true)

                    mounted (box (JArr [ JStr "x" ])) node (fun c _ ->
                        Expect.equal
                            (valueOf (querySelector c "input"))
                            ""
                            "a composite in a combobox is refused rather than throwing") ]

              bothStored "a rating filter chip" (JFloat 3.0) (box 3.0) (fun stored ->
                  ratingShows (filterOf (FormFieldKind.ratingDeclarative (state ()) 5 false)) stored)

              bothStored "a token filter chip" (JArr [ JStr "a"; JStr "b" ]) (box [ "a"; "b" ]) (fun stored ->
                  tokensShow (filterOf (FormFieldKind.tokensDeclarative (state ()) None true)) stored)

              bothStored
                  "a range filter chip's low-end change"
                  storedRange
                  (box ({ Min = 1.0; Max = 9.0 }: RangePair))
                  (fun stored ->
                      rangeKeepsMax
                          (filterOf (
                              FormFieldKind.Range(Some(FieldValue.ofRange (state ())), Some onRange, None, None, None)
                          ))
                          stored)

              bothStored
                  "a date range filter chip's start change"
                  storedDateRange
                  (box (
                      { From = "2026-01-01"
                        To = "2026-02-01" }
                      : DateTimeRangePair
                  ))
                  (fun stored ->
                      dateRangeKeepsTo
                          (filterOf (
                              FormFieldKind.DateTimeRange(
                                  Some(FieldValue.ofDateRange (state ())),
                                  Some onDateRange,
                                  DateTimeVariant.Date,
                                  None,
                                  None,
                                  None
                              )
                          ))
                          stored) ])
#endif
