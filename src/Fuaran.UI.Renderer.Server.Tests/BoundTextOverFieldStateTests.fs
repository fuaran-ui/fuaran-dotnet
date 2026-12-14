module Fuaran.UI.Renderer.Server.Tests.BoundTextOverFieldStateTests

// ============================================================================
//  A text slot bound to a `Binding.State` key that a FORM FIELD writes.
//
//  A declarative text field's `Binding<string>` is lowered to a
//  `Binding<JVal>` (`FieldValue.ofText`), so the key it seeds — and every value
//  an edit of the field writes — is held in the State store as a `JVal`
//  (`JStr "INC-4471"`), not as a bare string. A display node elsewhere in the
//  same tree may read that key as TEXT (`TextSource.Bound (Binding.State ...)`),
//  and nothing in the validator refuses the pair, so the renderer must render
//  it: the text slot shows the scalar's text.
//
//  Before the fix the text slot unboxed the stored `JVal` as a string with no
//  coercion: on .NET the cast threw and the slot rendered EMPTY; under Fable
//  the cast is erased, so the union object itself reached React as a child and
//  unmounted the whole application.
//
//  Every display renderer resolves a bound text slot through the one
//  `BindingResolver.resolveTextSource`, so the SSR document below and the
//  direct resolution both test what the client renderer does too.
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Server
open Fuaran.Core

let private key = "incident-ref"

let private contains (needle: string) (haystack: string) =
    haystack.Contains(needle, System.StringComparison.Ordinal)

/// A form whose text field writes `$state.incident-ref`, beside a Fact whose
/// value reads the same key as text. `factDefault` is the Fact's own declared
/// default — `None` reads only what the field seeded.
let private tree (factDefault: string option) : Node<obj> =
    Fuaran.stack
        "incident"
        { Defaults.stack with
            Children =
                [ Fuaran.form
                      "incident-form"
                      { Defaults.form with
                          Fields =
                              [ { Defaults.formField with
                                    Id = "incident-ref-field"
                                    Label = TextSource.Literal "Reference"
                                    Kind = FormFieldKind.textDeclarative (Binding.State(key, Some "INC-4471")) } ] }
                  Fuaran.factSpec
                      "incident-fact"
                      { Defaults.fact with
                          Label = TextSource.Literal "Incident"
                          Value = TextSource.Bound(Binding.State(key, factDefault)) } ] }

/// The Fact's value slot, rendered by the server renderer under `state`.
let private factValueHtml (state: Map<string, obj>) (factDefault: string option) : string =
    Render.render
        { BindingResolver.empty with
            State = state }
        (tree factDefault)

/// What an edit of the field writes: the field's `Binding<JVal>` value.
let private edited (text: string) : Map<string, obj> = Map.ofList [ key, box (JStr text) ]

[<Tests>]
let boundTextOverFieldStateTests =
    testList
        "a bound text slot over a State key a text field writes"
        [ test "the resolver reads a JVal scalar held under a State key as its text" {
              let text value =
                  BindingResolver.resolveTextSource
                      { BindingResolver.empty with
                          State = Map.ofList [ key, box value ] }
                      (TextSource.Bound(Binding.State(key, None)))

              Expect.equal (text (JStr "INC-4471")) "INC-4471" "a JStr reads as its string"
              Expect.equal (text (JInt 4471)) "4471" "a JInt reads as its digits"
              Expect.equal (text (JFloat 2.5)) "2.5" "a JFloat reads as its digits"
              Expect.equal (text (JBool true)) "true" "a JBool reads as its lower-case spelling"
          }

          test "a bare string under the key still reads as itself" {
              let text =
                  BindingResolver.resolveTextSource
                      { BindingResolver.empty with
                          State = Map.ofList [ key, box "INC-4471" ] }
                      (TextSource.Bound(Binding.State(key, None)))

              Expect.equal text "INC-4471" "the pre-existing string-valued store is unchanged"
          }

          test "a composite JVal under the key does not render as an object" {
              let resolution =
                  BindingResolver.resolveScalarText
                      { BindingResolver.empty with
                          State = Map.ofList [ key, box (JArr [ JStr "a" ]) ] }
                      (Binding.State(key, None))

              match resolution with
              | BindingResolver.Errored _ -> ()
              | other -> failtestf "a composite in a text slot must be an error, got %A" other
          }

          test "the Fact shows the field's seeded value on first render" {
              for factDefault in [ Some "INC-4471"; None ] do
                  let html = factValueHtml Map.empty factDefault

                  Expect.isTrue
                      (contains "<span>INC-4471</span>" html)
                      (sprintf "the fact value renders the seeded text (fact default %A):\n%s" factDefault html)
          }

          test "the Fact follows the key as the field is edited" {
              for factDefault in [ Some "INC-4471"; None ] do
                  let html = factValueHtml (edited "INC-5002") factDefault

                  Expect.isTrue
                      (contains "<span>INC-5002</span>" html)
                      (sprintf "the fact value renders the edited text (fact default %A):\n%s" factDefault html)

                  Expect.isFalse
                      (contains "<span>INC-4471</span>" html)
                      "the edited value replaces the seed in the fact"
          } ]
