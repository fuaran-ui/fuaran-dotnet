module Fuaran.UI.Tests.LocalBindingTests

// Phase 1152 — `Action.Dispatch` carries the IDL's `inProcessOnly` marking, which
// the generator renders as `[<Obsolete(…, false)>]`: FS0044 at every mention, and
// an error under this repo's `TreatWarningsAsErrors`. File-scoped rather than
// per-declaration because the mentions sit INSIDE `testList` expressions, where a
// lexical directive cannot be placed — this is the tightest form the file can
// express. A suite is not an authoring surface: these uses exist to PIN the marked
// case's behaviour, which is the one use the marking is not addressed to.
#nowarn "44"

#nowarn "3261"

open Expecto
open Fuaran.UI
open Fuaran.UI.Types

// ============================================================================
//  Typed-surface tests for `Binding<'T>.Local`.
//
//  Covers:
//   - The `binding.local` smart-ctor constructs a well-shaped `Binding.Local`
//     payload that round-trips its InitialFrom + FlushOn + Format + Parse.
//   - The renderer-side `BindingResolver.resolve` falls through a Local
//     binding to its `InitialFrom` source — proves the renderer-pre-render
//     read returns the model-side value, and the per-NodeId useState slot
//     is the only place the buffer-overlay lives.
//   - `Action.CommitLocal` is constructable + carries the typed nodeId.
//
//  These are unit tests of the `binding.local` CONSTRUCTOR: each builds the
//  binding as a standalone value and inspects the payload, which is exactly
//  the shape FUARAN044 requires to sit inside a FormFieldKind.Text/Number.
//  Wrapping them in a form field to satisfy the rule would change what is
//  under test from the binding to the field, so the code is suppressed here.
// fuaran-validator: disable FUARAN044 — constructor unit tests, no enclosing form field by design
//
//  Renderer-side React state behaviour (keystroke buffer / blur flush /
//  re-sync invariant) is exercised in the catalog's Playwright spec
//  (`samples/catalog/snapshot/local-bindings.spec.mts`) — those need a
//  real browser to drive the keyboard events and observe React's effect
//  cleanup, neither of which Expecto can simulate without dragging in
//  jsdom + react-test-renderer (not in this repo's package graph).
// ============================================================================

type private Msg =
    | SetSalary of decimal
    | NoOp

let private parseDecimalLenient (raw: string) : Result<decimal, string> =
    let cleaned = raw.Replace(",", "")

    match
        System.Decimal.TryParse(
            cleaned,
            System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture
        )
    with
    | true, v -> Ok v
    | false, _ -> Error(sprintf "could not parse '%s' as a decimal" raw)

let private formatThousands (v: decimal) : string =
    v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)

[<Tests>]
let tests =
    testList
        "Fuaran.UI.Binding.Local"
        [ test "binding.local constructs a Binding.Local with the supplied InitialFrom + FlushOn" {
              let initialFrom: Binding<decimal> = binding.state "salary" 50000m

              let b: Binding<decimal> =
                  binding.local
                      initialFrom
                      LocalFlushTrigger.OnBlur
                      (fun v -> Action.dispatch (SetSalary v))
                      (Some formatThousands)
                      parseDecimalLenient

              match b with
              | Binding.Local(flushOn, format, initialFrom, _, parse, _, _) ->
                  Expect.equal flushOn LocalFlushTrigger.OnBlur "FlushOn preserved"

                  match initialFrom with
                  | Binding.State(key, dv) ->
                      Expect.equal key "salary" "InitialFrom key preserved"
                      Expect.equal dv (Some 50000m) "InitialFrom default preserved"
                  | other -> failtestf "Expected Binding.State InitialFrom, got %A" other

                  Expect.equal (format 1000m) "1,000" "Format closure preserved"

                  match parse "1,000" with
                  | Ok v -> Expect.equal v 1000m "Parse strips commas"
                  | Error e -> failtestf "Expected parse Ok, got Error %s" e
              | other -> failtestf "Expected Binding.Local, got %A" other
          }

          test "binding.local's OnCommit obj-erases the typed Action<'Msg>" {
              let initialFrom: Binding<decimal> = binding.``static`` 0m

              let b: Binding<decimal> =
                  binding.local
                      initialFrom
                      LocalFlushTrigger.OnBlur
                      (fun v -> Action.dispatch (SetSalary v))
                      (Some formatThousands)
                      parseDecimalLenient

              match b with
              | Binding.Local(_, _, _, Some onCommit, _, _, _) ->
                  // OnCommit : 'T -> obj — the smart-ctor wraps the typed
                  // Action<'Msg> in a box; the renderer recovers via unbox.
                  let raw = onCommit 250000m
                  let recovered = unbox<Action<Msg>> raw

                  match recovered with
                  | Action.Dispatch(SetSalary v) -> Expect.equal v 250000m "Dispatched Msg payload preserved"
                  | other -> failtestf "Expected Action.Dispatch(SetSalary 250000m), got %A" other
              | other -> failtestf "Expected Binding.Local with Some onCommit, got %A" other
          }

          test "BindingResolver.resolve on Binding.Local falls through to InitialFrom" {
              let initialFrom: Binding<decimal> = binding.state "salary" 75000m

              let b: Binding<decimal> =
                  binding.local
                      initialFrom
                      LocalFlushTrigger.OnBlur
                      (fun v -> Action.dispatch (SetSalary v))
                      (Some formatThousands)
                      parseDecimalLenient

              let sources =
                  { Fuaran.UI.Renderer.BindingResolver.empty with
                      State = Map.ofList [ "salary", box 123456m ] }

              match Fuaran.UI.Renderer.BindingResolver.resolve sources b with
              | Fuaran.UI.Renderer.BindingResolver.Resolved v ->
                  Expect.equal v 123456m "Resolved value comes from the State source under InitialFrom's key"
              | other -> failtestf "Expected Resolved 123456m, got %A" other
          }

          test "BindingResolver falls through to InitialFrom default when sources empty" {
              let initialFrom: Binding<decimal> = binding.state "missing-key" 999m

              let b: Binding<decimal> =
                  binding.local
                      initialFrom
                      LocalFlushTrigger.OnBlur
                      (fun v -> Action.dispatch (SetSalary v))
                      (Some formatThousands)
                      parseDecimalLenient

              let sources = Fuaran.UI.Renderer.BindingResolver.empty

              match Fuaran.UI.Renderer.BindingResolver.resolve sources b with
              | Fuaran.UI.Renderer.BindingResolver.Resolved v ->
                  Expect.equal v 999m "Resolved value uses State binding's declared default"
              | other -> failtestf "Expected Resolved with declared default, got %A" other
          }

          test "Action.CommitLocal carries the typed nodeId" {
              let action: Action<Msg> = Action.CommitLocal "salary-input"

              match action with
              | Action.CommitLocal id -> Expect.equal id "salary-input" "NodeId preserved"
              | other -> failtestf "Expected Action.CommitLocal, got %A" other
          }

          test "LocalFlushTrigger.OnDebounce carries the millisecond payload" {
              let trigger = LocalFlushTrigger.OnDebounce 250

              match trigger with
              | LocalFlushTrigger.OnDebounce ms -> Expect.equal ms 250 "OnDebounce milliseconds preserved"
              | other -> failtestf "Expected OnDebounce 250, got %A" other
          }

          test "Defaults.localBinding's Parse returns the placeholder Error" {
              match Defaults.localBinding<decimal> with
              | Binding.Local(_, _, _, _, parse, _, _) ->
                  match parse "anything" with
                  | Error msg ->
                      Expect.stringContains
                          msg
                          "no Parse function"
                          "Defaults placeholder Parse returns an Error noting the gap"
                  | Ok _ -> failtest "Expected Defaults.localBinding.Parse to return Error"
              | other -> failtestf "Expected Defaults.localBinding to be Binding.Local, got %A" other
          }

          test
              "Phase 3359 — Binding.Local over Binding.Expr resolves synchronously on .NET and honours per-sources evaluator" {
              let exprInitial: Binding<float> =
                  Binding.Expr(
                      Fuaran.Compute.Binary(
                          Fuaran.Compute.Add,
                          Fuaran.Compute.ColExpr.Param "baseVal",
                          Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Cell.Float 25.0)
                      ),
                      Some
                          [ { From = Binding.State("base", Some(Fuaran.Core.JVal.JFloat 100.0))
                              Name = "baseVal"
                              Field = None } ]
                  )

              let localOverExpr: Binding<float> =
                  binding.local exprInitial LocalFlushTrigger.OnBlur (fun _ -> Action.dispatch NoOp) None (fun s ->
                      match System.Double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture) with
                      | true, v -> Ok v
                      | false, _ -> Error "not a float")

              let mutable evalCalls = 0
              let inner = Fuaran.UI.Renderer.BindingResolver.defaultComputeEvaluator

              let spy =
                  { new Fuaran.UI.Renderer.BindingResolver.IComputeEvaluator with
                      member _.Prepare(t) = inner.Prepare(t)
                      member _.ToTable(p) = inner.ToTable(p)

                      member _.EvalPrepared(resolve, env, pipeline, prepared) =
                          evalCalls <- evalCalls + 1
                          inner.EvalPrepared(resolve, env, pipeline, prepared)

                      member _.EvalPipeline(resolve, env, pipeline, input) =
                          inner.EvalPipeline(resolve, env, pipeline, input)

                      member _.FormatError(error) = inner.FormatError(error) }

              let sources =
                  Fuaran.UI.Renderer.BindingResolver.empty
                  |> Fuaran.UI.Renderer.BindingResolver.withComputeEvaluator spy

              match Fuaran.UI.Renderer.BindingResolver.resolveScalarFloat sources localOverExpr with
              | Fuaran.UI.Renderer.BindingResolver.Resolved v ->
                  Expect.equal v 125.0 "Local over Expr resolves synchronously on .NET"
                  Expect.equal evalCalls 1 "per-sources spy evaluator handled the Expr initial value"
              | other -> failtestf "Expected Resolved 125.0, got %A" other
          } ]
