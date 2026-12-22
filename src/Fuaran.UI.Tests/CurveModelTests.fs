module Fuaran.UI.Tests.CurveModel

// ============================================================================
//  Phase 2755 — the curve control's model, and the phase's acceptance line:
//  every value the control writes is one an `Interpolate` reading it accepts.
//
//  The model is pinned directly (the .NET runner mounts no DOM), and the
//  end-to-end leg resolves a `Transform` whose `Interpolate` reads its knots
//  from a NAMED LIST PARAMETER (`InterpolateParam`) bound to the State slot the
//  control writes — the stored shape is the control's own (an `obj list` of pairs),
//  so the resolver's knot-list flattening is exercised, not assumed.
// ============================================================================

open Expecto
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Renderer

let private scale (mn: float) (mx: float) : RangePair = { Min = mn; Max = mx }

let private xs = scale 0.0 100.0
let private ys = scale 0.0 1.0

let private ruleHolds (knots: (float * float) list) =
    Expect.isNone (Fuaran.UI.HostPrelude.Knots.check knots) (sprintf "the knot rule holds for %A" knots)

let private inside (knots: (float * float) list) =
    Expect.isNone
        (Fuaran.UI.HostPrelude.Knots.outside (xs.Min, xs.Max) (ys.Min, ys.Max) knots)
        (sprintf "every knot lies inside the scales: %A" knots)

/// Every gesture the control has, applied in a fixed rotation from a seed: the
/// four arrows, the page keys, Home / End and a pointer drag aimed well past
/// each neighbour and off the plot.
let private gestureRun (start: (float * float) list) (steps: int) : (float * float) list list =
    let keys =
        [ "ArrowUp"
          "ArrowRight"
          "ArrowRight"
          "PageUp"
          "ArrowLeft"
          "End"
          "ArrowDown"
          "PageDown"
          "Home" ]

    let rec go (knots: (float * float) list) (i: int) (acc: (float * float) list list) =
        if i = steps then
            List.rev acc
        else
            let n = List.length knots
            let k = i % n

            let next =
                if i % 4 = 3 then
                    // A drag aimed far outside: past the right neighbour and
                    // above the plot, then the clamp decides.
                    let target = CurveModel.fromView xs ys (CurveModel.width * 2.0, -50.0)
                    CurveModel.moveTo xs ys knots k target
                else
                    CurveModel.keyIntent xs ys knots k (List.item (i % keys.Length) keys)
                    |> Option.defaultValue knots

            go next (i + 1) (next :: acc)

    go start 0 []

let private kindOf (m: CurveMethod) : Fuaran.Compute.InterpKind =
    match m with
    | CurveMethod.Linear -> Fuaran.Compute.InterpKind.Linear
    | CurveMethod.Step -> Fuaran.Compute.InterpKind.Step
    | CurveMethod.MonotoneCubic -> Fuaran.Compute.InterpKind.MonotoneCubic

let private table =
    Fuaran.Core.Embedded
        { Schema = [ Fuaran.Core.Field.create "x" Fuaran.Core.FloatType ]
          Columns =
            [ Fuaran.Core.Column.ofFloats
                  "x"
                  (Fuaran.Core.Vector.ofList [ 0.0; 12.5; 50.0; 100.0 ])
                  Fuaran.Core.AllValid ] }

/// `y = interpolate(x) over $knots` — the knots read from a named list parameter
/// bound to the State slot a `Curve` field writes.
let private curveBinding (method: CurveMethod) : Binding<obj seq> =
    Binding.Transform(
        TransformSource.Data table,
        [ Fuaran.Compute.Derive(
              "y",
              Fuaran.Compute.InterpolateParam(
                  Fuaran.Compute.Col "x",
                  "knots",
                  kindOf method,
                  Fuaran.Compute.InterpOutside.Clamp
              )
          ) ],
        Some
            [ { From = Binding.State("curve", None)
                Name = "knots"
                Field = None } ]
    )

/// The pipeline evaluated over the knots as the control stores them.
let private evaluate (method: CurveMethod) (knots: (float * float) list) =
    let stored: obj =
        knots
        |> List.map (fun (x, y) -> box [ box x; box y ])
        |> box
        |> Unchecked.nonNull

    let sources =
        { BindingResolver.empty with
            State = Map.ofList [ "curve", stored ] }

    BindingResolver.resolve sources (curveBinding method)

[<Tests>]
let tests =
    testList
        "Phase 2755 — the curve control's model and the knot rule"
        [ test "the seeded straight line is a knot list the rule accepts" {
              let seeded = Fuaran.UI.Defaults.ControlValueDefaults.curve xs ys
              Expect.equal seeded [ (0.0, 0.0); (100.0, 1.0) ] "the line across the scales"
              ruleHolds seeded
          }

          test "every gesture keeps the knot rule and the scales, whatever it aims at" {
              let start = [ (0.0, 0.0); (10.0, 0.5); (10.05, 0.6); (100.0, 1.0) ]

              for knots in gestureRun start 200 do
                  ruleHolds knots
                  inside knots
          }

          test "a drag past a neighbour stops a gap short of it" {
              let knots = [ (0.0, 0.0); (40.0, 0.5); (60.0, 0.7); (100.0, 1.0) ]
              let moved = CurveModel.moveTo xs ys knots 1 (90.0, 0.5)
              let x1, _ = List.item 1 moved
              Expect.floatClose Accuracy.high x1 (60.0 - CurveModel.gap xs) "stopped short of knot 2"
          }

          test "neighbours too close to admit a move leave x where it is" {
              let knots = [ (0.0, 0.0); (50.0, 0.5); (50.1, 0.6); (50.15, 0.7); (100.0, 1.0) ]
              let moved = CurveModel.moveTo xs ys knots 2 (10.0, 0.9)
              Expect.equal (List.item 2 moved) (50.1, 0.9) "x held, y moved"
          }

          test "keys outside the control's set pass through" {
              let knots = Fuaran.UI.Defaults.ControlValueDefaults.curve xs ys
              Expect.isNone (CurveModel.keyIntent xs ys knots 0 "Tab") "Tab is the page's"
              Expect.isNone (CurveModel.keyIntent xs ys knots 5 "ArrowUp") "no knot 5"
          }

          test "a value that breaks the rule is shown as the seeded line" {
              Expect.equal
                  (CurveModel.shown xs ys [ (5.0, 0.1); (5.0, 0.2) ])
                  (Fuaran.UI.Defaults.ControlValueDefaults.curve xs ys)
                  "never drawn as given"
          }

          test "the announcement names both coordinates" {
              Expect.equal (CurveModel.valueText (12.5, 0.25)) "x 12.5, y 0.25" "invariant figures"
              Expect.equal (CurveModel.knotLabel "Response" 0 3) "Response, knot 1 of 3" "labelled knot"
          }

          test "the geometry round-trips through the drawing box" {
              let px, py = CurveModel.toView xs ys (25.0, 0.75)
              let x, y = CurveModel.fromView xs ys (px, py)
              Expect.floatClose Accuracy.high x 25.0 "x"
              Expect.floatClose Accuracy.high y 0.75 "y"
          }

          test "each method draws its own path" {
              let knots = [ (0.0, 0.0); (50.0, 1.0); (100.0, 0.5) ]
              let linear = CurveModel.path CurveMethod.Linear xs ys knots
              let step = CurveModel.path CurveMethod.Step xs ys knots
              let cubic = CurveModel.path CurveMethod.MonotoneCubic xs ys knots
              Expect.stringStarts linear "M " "starts at knot 0"
              Expect.isFalse (linear.Contains "C ") "linear has no curves"
              Expect.equal (step.Split("L ").Length - 1) 4 "two segments of a riser and a tread each"
              Expect.equal (cubic.Split("C ").Length - 1) 2 "one Bézier per span"
          }

          test "the monotone tangents follow the compute layer's slope rule" {
              // Secants 1 and -1 differ in sign, so the interior tangent is zero;
              // the ends take their segments' secants.
              Expect.equal (CurveModel.slopes [ (0.0, 0.0); (1.0, 1.0); (2.0, 0.0) ]) [| 1.0; 0.0; -1.0 |] "pinned"
          }

          test "the control's writes are values Interpolate accepts, through a named knot parameter" {
              let start = [ (0.0, 0.0); (12.5, 0.8); (50.0, 0.9); (100.0, 1.0) ]

              for method in [ CurveMethod.Linear; CurveMethod.Step; CurveMethod.MonotoneCubic ] do
                  for knots in start :: gestureRun start 24 do
                      match evaluate method knots with
                      | BindingResolver.Resolved rows ->
                          Expect.equal (Seq.length rows) 4 (sprintf "%A over %A answers every row" method knots)
                      | other -> failtestf "%A over %A was refused: %A" method knots other
          }

          test "a stored value that breaks the knot rule reaches Interpolate's own refusal" {
              match evaluate CurveMethod.Linear [ (5.0, 0.1); (5.0, 0.2) ] with
              | BindingResolver.Errored message ->
                  Expect.stringContains message "does not strictly increase" "InvalidKnots, with the rule's text"
              | other -> failtestf "expected the knot rule's refusal, got %A" other
          } ]
