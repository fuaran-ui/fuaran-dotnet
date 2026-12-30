module Fuaran.UI.Tests.NonStringTextBindingTests

// ============================================================================
//  Phase 2397 — non-string values in text-reading renderer arms.
//
//  Under Fable, `unbox<string>` is erased at runtime. When a State or Filter
//  key holds a raw number (or a wire `JVal` number/bool), a renderer arm that
//  reads it through `BindingResolver.tryResolve` or `tryResolveFieldValue`
//  without scalar coercion either threw on .NET (silently dropping the value)
//  or leaked the non-string into `ComboboxControl` / `Sanitize` under Fable
//  and crashed with `s.toLowerCase is not a function` / `value.trim is not a
//  function`.
//
//  Every text-reading arm now routes through `BindingResolver.tryResolveScalarText`,
//  which coerces both raw and wire scalars through `resolvedToCell` + `cellToText`
//  and refuses composites.
// ============================================================================

open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.ElementPlan

let private options: Binding<SelectOption list> =
    Binding.Static(
        Some
            [ { Value = "42"
                Label = TextSource.Literal "Forty-two" }
              { Value = "other"
                Label = TextSource.Literal "Other" } ]
    )

let private field (kind: FormFieldKind<obj>) : FormField<obj> =
    { Defaults.formField with
        Id = "f"
        Label = TextSource.Literal "Field"
        Kind = kind }

let private stateSources (stored: objnull) : BindingResolver.BindingSources =
    { BindingResolver.empty with
        State = Map.ofList [ "k", nonNull stored ] }

let private filterSources (stored: objnull) : BindingResolver.BindingSources =
    { BindingResolver.empty with
        Filters = Map.ofList [ "k", nonNull stored ] }

let rec private allProps (plan: Plan<obj>) : Prop list =
    match plan with
    | Plan.Element spec ->
        spec.Props
        @ (match spec.Content with
           | Content.Children children -> children |> List.collect allProps
           | _ -> [])
    | _ -> []

let private valueProp (plan: Plan<obj>) : string option =
    allProps plan
    |> List.tryPick (function
        | Prop.Value v -> Some v
        | _ -> None)

let private planContext (sources: BindingResolver.BindingSources) : PlanContext<obj, obj> =
    { Sources = sources
      Csp = Csp.CspMode.Permissive
      Collector = None
      Egress = Sanitize.denyNonLocalEgress
      NodeId = "n"
      Child = fun _ -> Plan.Nothing }

[<Tests>]
let nonStringTextBindingTests =
    testList
        "Phase 2397 — non-string resolved values read as text"
        [ test "tryResolveScalarText converts raw and wire scalars in State and refuses composites" {
              let cases: (string * objnull * string option) list =
                  [ "raw int", box 42, Some "42"
                    "raw float", box 42.5, Some "42.5"
                    "raw int64", box 9007199254740993L, Some "9007199254740993"
                    "raw bool true", box true, Some "true"
                    "raw bool false", box false, Some "false"
                    "raw string", box "hello", Some "hello"
                    "JInt", box (JInt 42), Some "42"
                    "JFloat", box (JFloat 42.5), Some "42.5"
                    "JBool", box (JBool true), Some "true"
                    "JStr", box (JStr "hello"), Some "hello"
                    "JArr composite", box (JArr [ JStr "a" ]), None
                    "JObj composite", box (JObj [ "a", JInt 1 ]), None
                    "host object", box (obj ()), None ]

              for label, stored, expected in cases do
                  let actual =
                      BindingResolver.tryResolveScalarText (stateSources stored) (Binding.State("k", None))

                  Expect.equal actual expected (sprintf "State holding %s" label)
          }

          test "tryResolveScalarText converts raw and wire scalars in Filter" {
              Expect.equal
                  (BindingResolver.tryResolveScalarText (filterSources (box 42)) (Binding.Filter("k", None)))
                  (Some "42")
                  "Filter holding raw int"

              Expect.equal
                  (BindingResolver.tryResolveScalarText (filterSources (box (JFloat 3.5))) (Binding.Filter("k", None)))
                  (Some "3.5")
                  "Filter holding JFloat"

              Expect.equal
                  (BindingResolver.tryResolveScalarText
                      (filterSources (box (JArr [ JStr "x" ])))
                      (Binding.Filter("k", None)))
                  None
                  "Filter holding composite is refused"
          }

          test "tryResolveScalarText follows Binding.Local initialFrom through scalar coercion" {
              let localBinding =
                  Binding.Local(LocalFlushTrigger.OnBlur, id, Binding.State("k", None), None, Ok, None, None)

              Expect.equal
                  (BindingResolver.tryResolveScalarText (stateSources (box 42)) localBinding)
                  (Some "42")
                  "Local over State raw int"

              Expect.equal
                  (BindingResolver.tryResolveScalarText (stateSources (box (JInt 99))) localBinding)
                  (Some "99")
                  "Local over State JInt"
          }

          test "InputPlan.fieldControl Combobox displays numeric and bool State values and refuses composites" {
              let combobox =
                  field (FormFieldKind.comboboxDeclarative options (Binding.State("k", None)) true)

              for stored, expected in
                  [ box 42, "42"
                    box 42.5, "42.5"
                    box (JInt 42), "42"
                    box (JFloat 42.5), "42.5"
                    box true, "true"
                    box (JBool false), "false"
                    box (JArr [ JStr "a" ]), "" ] do
                  let plan = InputPlan.fieldControl (stateSources stored) combobox

                  Expect.equal (valueProp plan) (Some expected) (sprintf "Combobox InputPlan value for %A" stored)
          }

          test "TabsModel.ofSpec matches numeric ActiveTag State against string tab tags" {
              let model =
                  TabsModel.ofSpec
                      (stateSources (box 2))
                      { Defaults.tabs with
                          Children = [ Fuaran.text "t1" "One"; Fuaran.text "t2" "Two" ]
                          TabTags = Some [ "1"; "2" ]
                          ActiveTag = Some(Binding.State("k", None)) }

              Expect.equal model.ActiveIndex 1 "numeric State 2 matches tag \"2\""
          }

          test "MediaPlan and DrawingSvg handle numeric State bindings without throwing" {
              let sources = stateSources (box 42)
              let pc = planContext sources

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

              let paint =
                  DrawingSvg.paintAttributes
                      sources
                      true
                      { Defaults.drawStyle with
                          Fill = Some(Binding.State("k", None))
                          Stroke = Some(Binding.State("k", None)) }

              Expect.equal paint.Fill (Some "none") "non-colour numeric fill sanitises to none"
              Expect.equal paint.Stroke (Some "none") "non-colour numeric stroke sanitises to none"
          } ]
