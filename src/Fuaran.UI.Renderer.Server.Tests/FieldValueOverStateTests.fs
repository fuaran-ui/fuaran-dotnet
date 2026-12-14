module Fuaran.UI.Renderer.Server.Tests.FieldValueOverStateTests

// ============================================================================
//  A form control's VALUE over a `Binding.State` key that holds a `JVal`.
//
//  A declarative field erases its value binding to `Binding<JVal>`
//  (`FieldValue.ofText` / `ofNumber` / `ofBool` …), so the key it seeds holds
//  a wire value (`JStr "INC-4471"`), as an `Action.SetState` write does; the
//  client's own edits store the raw string / float / bool. A control reads the
//  key through the typed VIEW of that binding, whose State arm carries no
//  decoder, so the generic unbox met a `JVal` where it expected the payload:
//  on .NET the cast threw and the control rendered empty (`value=""`); under
//  Fable the cast is erased, and the union object itself became the control's
//  value.
//
//  `BindingResolver.resolveFieldValue` reads a stored `JVal` through the
//  field's own payload decoder, keeps a raw stored value as it was, and
//  refuses a composite in a scalar slot. Every control plan and the submit
//  harvest read through it, so the client renderer is covered by the same
//  plans the server document below is built from.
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

let private options: Binding<SelectOption list> =
    Binding.Static(
        Some
            [ { Value = "low"
                Label = TextSource.Literal "Low" }
              { Value = "high"
                Label = TextSource.Literal "High" } ]
    )

let private field (id: string) (kind: FormFieldKind<obj>) : FormField<obj> =
    { Defaults.formField with
        Id = id
        Label = TextSource.Literal id
        Kind = kind }

/// One form, one field, rendered by the server renderer under `state`.
let private render (state: (string * obj) list) (f: FormField<obj>) : string =
    Render.render
        { BindingResolver.empty with
            State = Map.ofList state }
        (Fuaran.form "f" { Defaults.form with Fields = [ f ] })

let private text =
    field "t" (FormFieldKind.textDeclarative (Binding.State(key, Some "INC-4471")))

let private number =
    field "n" (FormFieldKind.numberDeclarative (Binding.State("qty", Some 7.0)))

let private check =
    field "c" (FormFieldKind.checkboxDeclarative (Binding.State("ok", Some false)))

let private choice =
    field "ch" (FormFieldKind.choiceDeclarative options (Binding.State("level", None)))

let private date =
    field "d" (FormFieldKind.dateTimeDeclarative (Binding.State("due", None)) DateTimeVariant.Date None None None)

[<Tests>]
let fieldValueOverStateTests =
    testList
        "a form control's value over a State key holding a JVal"
        [ test "a seeded text field shows its seed, whether the key is unwritten, a JVal or a raw string" {
              for state in [ []; [ key, box (JStr "INC-4471") ]; [ key, box "INC-4471" ] ] do
                  let html = render state text

                  Expect.isTrue
                      (contains "value=\"INC-4471\"" html)
                      (sprintf "the text input carries its seed (store %A):\n%s" state html)
          }

          test "a text field shows an edit, stored as a JVal or as the raw string" {
              for stored in [ box (JStr "INC-5002"); box "INC-5002" ] do
                  let html = render [ key, stored ] text

                  Expect.isTrue (contains "value=\"INC-5002\"" html) (sprintf "the edit shows (%A):\n%s" stored html)
                  Expect.isFalse (contains "INC-4471" html) "the edit replaces the seed"
          }

          test "a number field shows a JVal number and a raw float" {
              for stored in [ box (JFloat 42.5); box (JInt 42); box 42.5 ] do
                  let html = render [ "qty", stored ] number
                  let shown = if stored = box (JInt 42) then "42" else "42.5"

                  Expect.isTrue
                      (contains (sprintf "value=\"%s\"" shown) html)
                      (sprintf "the number input carries %s (%A):\n%s" shown stored html)
          }

          test "a checkbox is checked by a JVal true and by a raw true" {
              for stored in [ box (JBool true); box true ] do
                  let html = render [ "ok", stored ] check
                  Expect.isTrue (contains "checked" html) (sprintf "the checkbox is checked (%A):\n%s" stored html)
          }

          test "a choice selects the option a JVal names" {
              for stored in [ box (JStr "high"); box "high" ] do
                  let html = render [ "level", stored ] choice

                  Expect.isTrue
                      (contains "value=\"high\" selected" html
                       || contains "selected value=\"high\"" html)
                      (sprintf "the stored option is selected (%A):\n%s" stored html)
          }

          test "a date field shows a JVal date" {
              let html = render [ "due", box (JStr "2026-12-14") ] date
              Expect.isTrue (contains "value=\"2026-12-14\"" html) (sprintf "the date shows:\n%s" html)
          }

          test "a composite in a scalar field shows no value and harvests nothing" {
              let stored = box (JArr [ JStr "a" ])
              let html = render [ key, stored ] text
              Expect.isTrue (contains "value=\"\"" html) (sprintf "the control shows no value:\n%s" html)

              let fields =
                  SubmitPayload.harvestFields
                      { BindingResolver.empty with
                          State = Map.ofList [ key, stored ] }
                      [ text ]

              Expect.isEmpty fields "an unreadable value contributes nothing"
          }

          test "the submit harvest carries the stored value, not a wrapped JVal" {
              let fields =
                  SubmitPayload.harvestFields
                      { BindingResolver.empty with
                          State =
                              Map.ofList [ key, box (JStr "INC-5002"); "qty", box (JFloat 3.0); "ok", box (JBool true) ] }
                      [ text; number; check ]

              Expect.equal
                  fields
                  [ "t", JStr "INC-5002"; "n", JFloat 3.0; "c", JBool true ]
                  "each field harvests its own payload"
          } ]
