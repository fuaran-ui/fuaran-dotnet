module FableRender.RatingHitLayerTests

// ============================================================================
//  The rating control's click layer: the markup this renderer emits, and the
//  score each cell commits.
//
//  Where the cells LAND is layout, which this DOM does not do: that is
//  `tests/content-js/rating-geometry.mjs`, in a real browser, over a template of
//  the markup held here. A change to either shape changes both.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open FableRender.Dom
open FableRender.Expecto

[<Emit("Array.from($0.querySelectorAll($1))")>]
let private querySelectorAll (root: obj) (selector: string) : obj array = jsNative

[<Emit("$0.className")>]
let private className (el: obj) : string = jsNative

[<Emit("$0.click()")>]
let private click (el: obj) : unit = jsNative

/// A five-star rating with halves whose change handler hands back the score it was given.
let private rating: FormFieldKind<obj> =
    FormFieldKind.ratingControl (
        Binding.Static(Some 0.0),
        onChange = (fun score -> Action.dispatch (box score)),
        max = 5,
        allowHalf = true
    )

let private inForm: Node<obj> =
    Fuaran.form
        "hits-form"
        { Defaults.form with
            Fields =
                [ { Defaults.formField with
                      Id = "hits-field"
                      Label = TextSource.Literal "Stars"
                      Kind = rating } ] }

let private asChip: Node<obj> =
    Fuaran.filters
        "hits-filters"
        [ { Defaults.filter with
              Kind = rating
              Label = TextSource.Literal "Stars"
              Name = "hits-chip" } ]

let private holds (node: Node<obj>) (controlClass: string) () =
    let container = newContainer ()
    let root = createRoot container
    let dispatched = ResizeArray<obj>()

    try
        flushSync (fun () ->
            rootRender
                root
                (Render.render (Render.RenderContext.create BindingResolver.empty dispatched.Add node) node))

        Expect.equal
            (querySelectorAll container "[role=slider]"
             |> Array.map className
             |> List.ofArray)
            [ controlClass + " fuaran-rating" ]
            "one slider, under the control's own class and the rating's"

        Expect.equal
            (querySelectorAll container "[role=slider] > .fuaran-rating-star").Length
            5
            "five stars, children of the slider"

        Expect.equal
            (querySelectorAll container "[role=slider] > .fuaran-rating-hits").Length
            1
            "one click layer, a child of the slider"

        let cells =
            querySelectorAll container "[role=slider] > .fuaran-rating-hits > .fuaran-rating-hit"

        for cell in cells do
            flushSync (fun () -> click cell)

        Expect.equal
            (dispatched |> Seq.map unbox<float> |> List.ofSeq)
            [ for i in 1..10 -> float i / 2.0 ]
            "ten cells, each committing the next half star"
    finally
        flushSync (fun () -> rootUnmount root)
        removeContainer container

let tests =
    testList
        "The rating control's click layer"
        [ testCase "in a form" (holds inForm "fuaran-form-field-control")
          testCase "as a filter chip" (holds asChip "fuaran-filter-control") ]
#endif
