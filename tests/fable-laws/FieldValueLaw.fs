module FableLaws.FieldValueLaw

// ============================================================================
//  Law 24: a form control's value over a State key holding a wire value is the
//  field's PAYLOAD on both pipelines.
//
//  A declarative field's seed and an `Action.SetState` write store a `JVal`
//  under the key; the client's own edit stores the raw payload. The control
//  plans read the key through the typed view of the field's binding, whose
//  State arm carries no decoder: the generic unbox threw on .NET (an empty
//  control) and was erased under Fable, so the union object itself became the
//  control's value. Each case states the value, and a value of the wrong
//  runtime type is a violation on its own, so the Fable leg strays alone
//  rather than only by comparison.
// ============================================================================

open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.ElementPlan

type FieldValueLaw = { Lines: string list; Violations: int }

let private field (kind: FormFieldKind<obj>) : FormField<obj> =
    { Defaults.formField with
        Id = "f"
        Label = TextSource.Literal "f"
        Kind = kind }

let private sources (stored: obj) : BindingResolver.BindingSources =
    { BindingResolver.empty with
        State = Map.ofList [ "k", stored ] }

/// Every property of a plan tree, in document order.
let rec private props (plan: Plan<obj>) : Prop list =
    match plan with
    | Plan.Element spec ->
        spec.Props
        @ (match spec.Content with
           | Content.Children children -> children |> List.collect props
           | _ -> [])
    | _ -> []

let private control (kind: FormFieldKind<obj>) (stored: obj) : Prop list =
    props (InputPlan.fieldControl (sources stored) (field kind))

let private valueOf (ps: Prop list) : obj option =
    ps
    |> List.tryPick (fun p ->
        match p with
        | Prop.Value v -> Some(box v)
        | _ -> None)

let private checkedOf (ps: Prop list) : obj option =
    ps
    |> List.tryPick (fun p ->
        match p with
        | Prop.Checked(on, _) -> Some(box on)
        | _ -> None)

let private textField =
    FormFieldKind.textDeclarative (Binding.State("k", Some "seed"))

let private comboboxField =
    FormFieldKind.comboboxDeclarative
        (Binding.Static(
            Some
                [ { Value = "42"
                    Label = TextSource.Literal "Forty-two" }
                  { Value = "other"
                    Label = TextSource.Literal "Other" } ]
        ))
        (Binding.State("k", None))
        true

let private numberField =
    FormFieldKind.numberDeclarative (Binding.State("k", Some 1.0))

let private checkField =
    FormFieldKind.checkboxDeclarative (Binding.State("k", Some false))

let private row (name: string) (ok: bool) (detail: string) : string * int =
    if ok then
        "FIELD-VALUE ok " + name, 0
    else
        "FIELD-VALUE FAIL " + name + " " + detail, 1

let private textCase (name: string) (kind: FormFieldKind<obj>) (stored: obj) (expected: string) =
    match valueOf (control kind stored) with
    | Some(:? string as s) ->
        try
            // Exercise ToLowerInvariant (ComboboxControl's query filter path) so a
            // Fable-erased non-string cannot slip past.
            let _ = s.ToLowerInvariant()
            row name (s = expected) ("got " + s)
        with ex ->
            row name false ("ToLowerInvariant threw: " + ex.Message)
    | Some _ -> row name false "got a non-string value"
    | None -> row name false "got no value"

let private checkCase (name: string) (stored: obj) =
    match checkedOf (control checkField stored) with
    | Some(:? bool as b) -> row name b "got false"
    | Some _ -> row name false "got a non-bool state"
    | None -> row name false "got no state"

let private harvestCase (name: string) (stored: obj) =
    match SubmitPayload.harvestFields (sources stored) [ field textField ] with
    | [ _, JStr s ] ->
        match box s with
        | :? string as t -> row name (t = "INC-4471") ("got " + t)
        | _ -> row name false "got a wrapped value"
    | _ -> row name false "got no single string field"

let fieldValueLaw () : FieldValueLaw =
    let rows =
        [ textCase "text-jstr" textField (box (JStr "INC-4471")) "INC-4471"
          textCase "text-string" textField (box "INC-4471") "INC-4471"
          textCase "text-raw-int" textField (box 42) "42"
          textCase "text-jint" textField (box (JInt 42)) "42"
          textCase "text-composite" textField (box (JArr [ JStr "a" ])) ""
          textCase "combobox-raw-int" comboboxField (box 42) "42"
          textCase "combobox-raw-float" comboboxField (box 42.5) "42.5"
          textCase "combobox-jint" comboboxField (box (JInt 42)) "42"
          textCase "combobox-jfloat" comboboxField (box (JFloat 42.5)) "42.5"
          textCase "combobox-jbool" comboboxField (box (JBool true)) "true"
          textCase "combobox-raw-bool" comboboxField (box true) "true"
          textCase "combobox-composite" comboboxField (box (JArr [ JStr "a" ])) ""
          textCase "number-jfloat" numberField (box (JFloat 42.5)) "42.5"
          textCase "number-jint" numberField (box (JInt 42)) "42"
          textCase "number-float" numberField (box 42.5) "42.5"
          checkCase "check-jbool" (box (JBool true))
          checkCase "check-bool" (box true)
          harvestCase "harvest-jstr" (box (JStr "INC-4471"))
          harvestCase "harvest-string" (box "INC-4471") ]

    { Lines = rows |> List.map fst
      Violations = rows |> List.sumBy snd }
