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
open Fuaran.UI.Types
open Fuaran.UI.Renderer

type StateTextLaw = { Lines: string list; Violations: int }

let private cases: (string * obj * string) list =
    [ "jstr", box (JStr "INC-4471"), "INC-4471"
      "jint", box (JInt 4471), "4471"
      "jfloat", box (JFloat 2.5), "2.5"
      "jbool", box (JBool true), "true"
      "string", box "INC-4471", "INC-4471"
      "composite", box (JArr [ JStr "a" ]), "" ]

let stateTextLaw () : StateTextLaw =
    let rows =
        cases
        |> List.map (fun (name, stored, expected) ->
            let got: obj =
                box (
                    BindingResolver.resolveTextSource
                        { BindingResolver.empty with
                            State = Map.ofList [ "k", stored ] }
                        (TextSource.Bound(Binding.State("k", None)))
                )

            match got with
            | :? string as s when s = expected -> "STATE-TEXT ok " + name, 0
            | :? string as s -> "STATE-TEXT FAIL " + name + " got " + s, 1
            | _ -> "STATE-TEXT FAIL " + name + " got a non-string", 1)

    { Lines = rows |> List.map fst
      Violations = rows |> List.sumBy snd }
