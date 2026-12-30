module FableLaws.StateTextLaw

// ============================================================================
//  Law 22: a bound text slot over a State key holding a wire value reads as
//  that value's TEXT on both pipelines.
//
//  A form field's seed and an `Action.SetState` write store a `JVal` under the
//  key; a display node may read the same key through `TextSource.Bound`. The
//  generic unbox threw on .NET (an empty slot) and was erased under Fable, so
//  the union object itself reached the renderer as a text child. Each case
//  states the text, and a result that is not a string is a violation on its
//  own, so the Fable leg strays alone rather than only by comparison.
// ============================================================================

open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.ElementPlan

type StateTextLaw = { Lines: string list; Violations: int }

let private cases: (string * obj * string) list =
    [ "jstr", box (JStr "INC-4471"), "INC-4471"
      "jint", box (JInt 4471), "4471"
      "jfloat", box (JFloat 2.5), "2.5"
      "jbool", box (JBool true), "true"
      "string", box "INC-4471", "INC-4471"
      "raw-int", box 4471, "4471"
      "raw-float", box 2.5, "2.5"
      "raw-bool", box true, "true"
      "composite", box (JArr [ JStr "a" ]), "" ]

let private checkText (name: string) (got: obj) (expected: string) : string * int =
    match got with
    | :? string as s when s = expected ->
        // Exercise a string prototype method so Fable type erasure cannot hide a
        // non-string (e.g. a JS number throwing `toLowerCase is not a function`).
        let _ = s.ToLowerInvariant()
        "STATE-TEXT ok " + name, 0
    | :? string as s -> "STATE-TEXT FAIL " + name + " got " + s, 1
    | _ -> "STATE-TEXT FAIL " + name + " got a non-string", 1

let private planContext (sources: BindingResolver.BindingSources) : PlanContext<obj, obj> =
    { Sources = sources
      Csp = Csp.CspMode.Permissive
      Collector = None
      Egress = Sanitize.denyNonLocalEgress
      NodeId = "n"
      Child = fun _ -> Plan.Nothing }

let stateTextLaw () : StateTextLaw =
    let stateRows =
        cases
        |> List.map (fun (name, stored, expected) ->
            let got: obj =
                box (
                    BindingResolver.resolveTextSource
                        { BindingResolver.empty with
                            State = Map.ofList [ "k", stored ] }
                        (TextSource.Bound(Binding.State("k", None)))
                )

            checkText name got expected)

    let filterRow =
        let got: obj =
            box (
                BindingResolver.resolveTextSource
                    { BindingResolver.empty with
                        Filters = Map.ofList [ "k", box 4471 ] }
                    (TextSource.Bound(Binding.Filter("k", None)))
            )

        checkText "filter-raw-int" got "4471"

    let numSources =
        { BindingResolver.empty with
            State = Map.ofList [ "k", box 42 ] }

    let pc = planContext numSources

    let mediaRow =
        try
            let _ =
                MediaPlan.link
                    pc
                    { Defaults.link with
                        Href = Binding.State("k", None)
                        Label = TextSource.Literal "go" }
                    []

            let _ =
                MediaPlan.image
                    pc
                    { Defaults.image with
                        Src = Binding.State("k", None)
                        Alt = TextSource.Literal "img" }
                    []

            let _ =
                MediaPlan.media
                    pc
                    { Defaults.media with
                        Src = Binding.State("k", None)
                        Label = TextSource.Literal "vid" }
                    []

            let _ =
                MediaPlan.embed
                    pc
                    { Defaults.embed with
                        Src = Some(Binding.State("k", None)) }
                    []

            "STATE-TEXT ok media-raw-int", 0
        with ex ->
            "STATE-TEXT FAIL media-raw-int threw: " + ex.Message, 1

    let tabsRow =
        let tabSources =
            { BindingResolver.empty with
                State = Map.ofList [ "k", box 2 ] }

        let plan =
            TabsModel.ofSpec
                tabSources
                { Defaults.tabs with
                    Children = [ Fuaran.text "t1" "One"; Fuaran.text "t2" "Two" ]
                    TabTags = Some [ "1"; "2" ]
                    ActiveTag = Some(Binding.State("k", None)) }

        if plan.ActiveIndex = 1 then
            "STATE-TEXT ok tabs-active-tag-raw-int", 0
        else
            "STATE-TEXT FAIL tabs-active-tag-raw-int index=" + string plan.ActiveIndex, 1

    let svgRow =
        try
            let paint =
                DrawingSvg.paintAttributes
                    numSources
                    true
                    { Defaults.drawStyle with
                        Fill = Some(Binding.State("k", None))
                        Stroke = Some(Binding.State("k", None)) }

            match paint.Fill, paint.Stroke with
            | Some "none", Some "none" -> "STATE-TEXT ok svg-paint-raw-int", 0
            | f, s -> sprintf "STATE-TEXT FAIL svg-paint-raw-int fill=%A stroke=%A" f s, 1
        with ex ->
            "STATE-TEXT FAIL svg-paint-raw-int threw: " + ex.Message, 1

    let rows = stateRows @ [ filterRow; mediaRow; tabsRow; svgRow ]

    { Lines = rows |> List.map fst
      Violations = rows |> List.sumBy snd }
