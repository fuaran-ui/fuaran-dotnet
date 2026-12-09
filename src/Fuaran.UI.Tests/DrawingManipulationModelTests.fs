module Fuaran.UI.Tests.DrawingManipulationModelTests

open System
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer

module M = DrawingManipulationModel

let private vb (minX, minY, w, h) : ViewBox =
    { MinX = minX
      MinY = minY
      Width = w
      Height = h }

let private rect (l, t, w, h) : M.Rect =
    { Left = l
      Top = t
      Width = w
      Height = h }

let private noMods: M.KeyModifiers =
    { Shift = false
      Ctrl = false
      Meta = false
      Alt = false }

let private fullManip: DrawingManipulation =
    { X =
        Some
            { Defaults.drawingAxisBinding "canvas.x" with
                Initial = Some 0.0
                Sensitivity = Some 0.5
                Step = Some 1.0 }
      Y =
        Some
            { Defaults.drawingAxisBinding "canvas.y" with
                Initial = Some 2.0
                Min = Some -10.0
                Max = Some 10.0
                Sensitivity = Some -0.5
                Step = Some 2.0 }
      PanX =
        Some
            { Defaults.drawingAxisBinding "canvas.panX" with
                Initial = Some 0.0
                Min = Some -50.0
                Max = Some 50.0
                Step = Some 5.0 }
      PanY =
        Some
            { Defaults.drawingAxisBinding "canvas.panY" with
                Initial = Some 0.0
                Min = Some -50.0
                Max = Some 50.0
                Step = Some 5.0 }
      Zoom =
        Some
            { Defaults.drawingAxisBinding "canvas.zoom" with
                Initial = Some 1.0
                Min = Some 0.25
                Max = Some 4.0 }
      Reset = true }

let private defectsOf (node: Node<obj>) : PreEmitValidate.PreEmitDefect list =
    match PreEmitValidate.validate node with
    | Ok() -> []
    | Error ds -> ds

let private codesOf (node: Node<obj>) : string list =
    defectsOf node
    |> List.map (fun d ->
        let code, _, _ = PreEmitValidate.describe d
        code)

[<Tests>]
let drawingManipulationModelTests =
    testList
        "DrawingManipulationModel & Phase 3076 validation"
        [ test "xMidYMid meet viewBox inversion handles wide letterboxing and pillarboxed rects" {
              // 100x50 viewBox in a 400x100 rect: scale = min(4, 2) = 2; rendered 200x100; offsetX = 10 + 100 = 110.
              let v = vb (10.0, 20.0, 100.0, 50.0)
              let r = rect (10.0, 5.0, 400.0, 100.0)
              Expect.equal (M.uniformScale v r) (Some 2.0) "uniform scale uses min(rw/vw, rh/vh)"

              match M.clientToViewBox v r 110.0 5.0 with
              | Some(vx, vy) ->
                  Expect.floatClose Accuracy.high vx 10.0 "origin X maps to minX"
                  Expect.floatClose Accuracy.high vy 20.0 "origin Y maps to minY"
              | None -> failtest "expected Some viewBox coordinate"

              match M.clientToViewBox v r 310.0 105.0 with
              | Some(vx, vy) ->
                  Expect.floatClose Accuracy.high vx 110.0 "far corner X maps to minX + width"
                  Expect.floatClose Accuracy.high vy 70.0 "far corner Y maps to minY + height"
              | None -> failtest "expected Some far corner"

              match M.clientDeltaToViewBox v r 20.0 -10.0 with
              | Some(dvx, dvy) ->
                  Expect.floatClose Accuracy.high dvx 10.0 "delta X divides by uniform scale"
                  Expect.floatClose Accuracy.high dvy -5.0 "delta Y divides by uniform scale"
              | None -> failtest "expected Some delta"

              Expect.isNone (M.uniformScale (vb (0.0, 0.0, 0.0, 100.0)) r) "zero-width viewBox is guarded"
              Expect.isNone (M.uniformScale v (rect (0.0, 0.0, 0.0, 100.0))) "zero-width rect is guarded"
              Expect.isNone (M.clientDeltaToViewBox v r Double.NaN 1.0) "NaN client delta is guarded"
          }

          test "pointerDragMode routes primary, fallback pan, and secondary pan cleanly" {
              Expect.equal (M.pointerDragMode fullManip 0 false) (Some M.DragMode.PrimaryDrag) "left button -> primary"
              Expect.equal (M.pointerDragMode fullManip 0 true) (Some M.DragMode.SecondaryPan) "Shift+left -> pan"
              Expect.equal (M.pointerDragMode fullManip 1 false) (Some M.DragMode.SecondaryPan) "middle -> pan"
              Expect.equal (M.pointerDragMode fullManip 2 false) (Some M.DragMode.SecondaryPan) "right -> pan"

              let panOnly =
                  { Defaults.drawingManipulation with
                      PanX = Some(Defaults.drawingAxisBinding "p.x") }

              Expect.equal
                  (M.pointerDragMode panOnly 0 false)
                  (Some M.DragMode.SecondaryPan)
                  "pan-only falls back to SecondaryPan on primary button"

              let dragOnly =
                  { Defaults.drawingManipulation with
                      X = Some(Defaults.drawingAxisBinding "d.x") }

              Expect.isNone (M.pointerDragMode dragOnly 2 false) "right-click is never intercepted without pan"
              Expect.isFalse (M.hasSecondaryPan dragOnly) "hasSecondaryPan is false when panX/panY absent"
          }

          test
              "dragUpdates computes from gesture-start snapshot with sensitivity inversion, clamping and no-op suppression" {
              let v = vb (0.0, 0.0, 100.0, 100.0)
              let r = rect (0.0, 0.0, 200.0, 200.0) // scale = 2.0
              let start = Map.ofList [ "canvas.x", 1.0; "canvas.y", 2.0 ]

              // Move (+20, +40) CSS px => (+10, +20) viewBox => x: 1 + 10*0.5 = 6.0; y: 2 + 20*(-0.5) = -8.0
              let u1 =
                  M.dragUpdates fullManip M.DragMode.PrimaryDrag v r (0.0, 0.0) (20.0, 40.0) start start

              Expect.equal u1 [ "canvas.x", 6.0; "canvas.y", -8.0 ] "delta applies sensitivity with y inversion"

              // No-op suppression when current already equals target
              let cur = Map.ofList [ "canvas.x", 6.0; "canvas.y", -8.0 ]

              let u2 =
                  M.dragUpdates fullManip M.DragMode.PrimaryDrag v r (0.0, 0.0) (20.0, 40.0) start cur

              Expect.equal u2 [] "unchanged clamped values produce no redundant writes"

              // Clamping y at -10.0 when dragged far down
              let u3 =
                  M.dragUpdates fullManip M.DragMode.PrimaryDrag v r (0.0, 0.0) (0.0, 200.0) start start

              Expect.equal u3 [ "canvas.y", -10.0 ] "y clamps to min=-10 and omits unchanged x"
          }

          test "twoFingerUpdates drives pan and multiplicative pinch zoom cleanly" {
              let v = vb (0.0, 0.0, 100.0, 100.0)
              let r = rect (0.0, 0.0, 100.0, 100.0) // scale = 1.0

              let start =
                  Map.ofList [ "canvas.panX", 0.0; "canvas.panY", 0.0; "canvas.zoom", 1.0 ]

              let u =
                  M.twoFingerUpdates fullManip v r (50.0, 50.0, 40.0) (60.0, 45.0, 80.0) start start

              Expect.equal u [ "canvas.panX", 10.0; "canvas.panY", -5.0; "canvas.zoom", 2.0 ] "pan + 2x pinch zoom"

              // Zero startDist is guarded (no NaN/Infinity zoom write)
              let uZero =
                  M.twoFingerUpdates fullManip v r (50.0, 50.0, 0.0) (50.0, 50.0, 50.0) start start

              Expect.equal uZero [] "zero start distance produces no zoom write"
          }

          test "wheel zoom enforces scroll-safety gate, deltaMode normalisation, clamping and step cap" {
              Expect.isFalse (M.isWheelArmed false false false false) "unfocused plain wheel NEVER hijacks scroll"
              Expect.isTrue (M.isWheelArmed true false false false) "focused drawing arms wheel zoom"
              Expect.isTrue (M.isWheelArmed false true false false) "Ctrl/trackpad-pinch arms wheel zoom unfocused"
              Expect.isTrue (M.isWheelArmed false false true false) "Meta arms wheel zoom"
              Expect.isTrue (M.isWheelArmed false false false true) "Alt arms wheel zoom"

              let z = fullManip.Zoom.Value

              match M.wheelZoomNext z 1.0 -100.0 0 with
              | Some next -> Expect.floatClose Accuracy.high next 1.15 "scroll up 100px zooms in by 1.15x"
              | None -> failtest "expected zoom in"

              // Extreme deltaY is capped at 3 steps (1.15^3)
              match M.wheelZoomNext z 1.0 -5000.0 0 with
              | Some next -> Expect.floatClose Accuracy.high next (Math.Pow(1.15, 3.0)) "wheel delta caps at 3 steps"
              | None -> failtest "expected capped zoom"

              // Already at max (4.0) zooming in produces None
              Expect.isNone (M.wheelZoomNext z 4.0 -100.0 0) "no-op when already at upper zoom bound"
          }

          test "resetUpdates and cancelRestoreUpdates honour Reset flag and omit unchanged keys" {
              let cur =
                  Map.ofList
                      [ "canvas.x", 5.0
                        "canvas.y", 2.0 // already equal to initial 2.0
                        "canvas.panX", 10.0
                        "canvas.panY", 0.0
                        "canvas.zoom", 2.5 ]

              let resets = M.resetUpdates fullManip cur

              Expect.equal
                  resets
                  [ "canvas.x", 0.0; "canvas.panX", 0.0; "canvas.zoom", 1.0 ]
                  "reset writes only channels differing from initial"

              let noReset = { fullManip with Reset = false }
              Expect.equal (M.resetUpdates noReset cur) [] "reset disabled produces no writes"

              let start = Map.ofList [ "canvas.x", 1.0; "canvas.y", 2.0 ]
              let restored = M.cancelRestoreUpdates fullManip start cur
              Expect.equal restored [ "canvas.x", 1.0 ] "cancel restores only modified channels"
          }

          test
              "keyIntent covers arrows, Shift pan / coarse, Ctrl fine, +/- zoom, 0/Home reset, Escape, Tab pass-through and browser shortcut preservation" {
              let v = vb (0.0, 0.0, 100.0, 100.0)

              let cur =
                  Map.ofList
                      [ "canvas.x", 0.0
                        "canvas.y", 2.0
                        "canvas.panX", 0.0
                        "canvas.panY", 0.0
                        "canvas.zoom", 1.0 ]

              Expect.equal (M.keyIntent fullManip v "Tab" noMods cur) M.KeyOutcome.Unhandled "Tab never intercepted"

              Expect.equal
                  (M.keyIntent fullManip v "Tab" { noMods with Shift = true } cur)
                  M.KeyOutcome.Unhandled
                  "Shift+Tab never intercepted"

              Expect.equal (M.keyIntent fullManip v "Escape" noMods cur) M.KeyOutcome.CancelDrag "Escape cancels drag"

              Expect.equal
                  (M.keyIntent fullManip v "ArrowRight" noMods cur)
                  (M.KeyOutcome.Updates [ "canvas.x", 1.0 ])
                  "ArrowRight advances x by +step"

              // y has negative sensitivity (-0.5), so ArrowDown (+1 * -1 * 2.0) moves y from 2.0 to 0.0
              Expect.equal
                  (M.keyIntent fullManip v "ArrowDown" noMods cur)
                  (M.KeyOutcome.Updates [ "canvas.y", 0.0 ])
                  "ArrowDown respects negative y sensitivity sign"

              // Shift+ArrowRight targets panX when declared
              Expect.equal
                  (M.keyIntent fullManip v "ArrowRight" { noMods with Shift = true } cur)
                  (M.KeyOutcome.Updates [ "canvas.panX", 5.0 ])
                  "Shift+ArrowRight pans panX"

              // Ctrl+ArrowRight is fine 0.1x on x
              Expect.equal
                  (M.keyIntent fullManip v "ArrowRight" { noMods with Ctrl = true } cur)
                  (M.KeyOutcome.Updates [ "canvas.x", 0.1 ])
                  "Ctrl+ArrowRight nudges x by 0.1x"

              // Without panX, Shift+ArrowRight is coarse 10x on x
              let noPan =
                  { fullManip with
                      PanX = None
                      PanY = None }

              Expect.equal
                  (M.keyIntent noPan v "ArrowRight" { noMods with Shift = true } cur)
                  (M.KeyOutcome.Updates [ "canvas.x", 10.0 ])
                  "Shift+ArrowRight is 10x coarse when panX absent"

              // Zoom in/out and browser Ctrl+Plus / Ctrl+0 preservation
              Expect.equal
                  (M.keyIntent fullManip v "+" noMods cur)
                  (M.KeyOutcome.Updates [ "canvas.zoom", 1.15 ])
                  "+ zooms in by 1.15x"

              Expect.equal
                  (M.keyIntent fullManip v "+" { noMods with Ctrl = true } cur)
                  M.KeyOutcome.Unhandled
                  "Ctrl++ preserves browser zoom"

              Expect.equal
                  (M.keyIntent fullManip v "0" { noMods with Ctrl = true } cur)
                  M.KeyOutcome.Unhandled
                  "Ctrl+0 preserves browser zoom reset"

              let shifted = Map.add "canvas.x" 3.0 cur

              Expect.equal
                  (M.keyIntent fullManip v "0" noMods shifted)
                  (M.KeyOutcome.Updates [ "canvas.x", 0.0 ])
                  "plain 0 resets channels when reset=true"
          }

          test "ariaKeyShortcuts advertises ONLY declared capabilities and updatesToAction emits SetState/Chain" {
              let xOnly =
                  { Defaults.drawingManipulation with
                      X = Some(Defaults.drawingAxisBinding "c.x") }

              Expect.equal
                  (M.ariaKeyShortcuts xOnly)
                  "ArrowLeft ArrowRight"
                  "drag-x-only advertises only horizontal arrows"

              Expect.equal
                  (M.ariaKeyShortcuts fullManip)
                  "ArrowLeft ArrowRight ArrowUp ArrowDown Shift+ArrowLeft Shift+ArrowRight Shift+ArrowUp Shift+ArrowDown + - 0 Home"
                  "full manipulation advertises all active keys"

              Expect.isNone (M.updatesToAction<obj> []) "empty updates -> None"

              match M.updatesToAction<obj> [ "c.x", 2.0 ] with
              | Some(Action.SetState("c.x", Some(JVal.JFloat 2.0), None)) -> ()
              | other -> failtestf "expected single Action.SetState, got %A" other

              match M.updatesToAction<obj> [ "c.x", 2.0; "c.y", 3.0 ] with
              | Some(Action.Chain [ Action.SetState("c.x", Some(JVal.JFloat 2.0), None)
                                    Action.SetState("c.y", Some(JVal.JFloat 3.0), None) ]) -> ()
              | other -> failtestf "expected Action.Chain of Action.SetState, got %A" other
          }

          test "BindingWalk records Manipulation state keys as both reads and writes" {
              let node: Node<obj> =
                  Fuaran.drawing "d-walk" (vb (0.0, 0.0, 100.0, 100.0)) []
                  |> Fuaran.withManipulation fullManip

              let facts = BindingWalk.collect node

              for k in [ "canvas.x"; "canvas.y"; "canvas.panX"; "canvas.panY"; "canvas.zoom" ] do
                  Expect.isTrue (Set.contains k facts.StateKeys.Reads) (sprintf "%s recorded as state read" k)
                  Expect.isTrue (Set.contains k facts.StateKeys.WriteKeys) (sprintf "%s recorded as state write" k)
          }

          test "PreEmitValidate enforces FUARAN184-FUARAN189 and accepts valid manipulation" {
              let validNode: Node<obj> =
                  Fuaran.drawing "d-ok" (vb (0.0, 0.0, 100.0, 100.0)) []
                  |> Fuaran.withManipulation fullManip

              let validErrors =
                  defectsOf validNode
                  |> List.filter (fun d ->
                      let _, sev, _ = PreEmitValidate.describe d
                      sev = Severity.Error)

              Expect.isEmpty validErrors "valid manipulation produces zero PreEmitValidate errors"

              // FUARAN184: empty manipulation
              let n184: Node<obj> =
                  Fuaran.drawing "d-184" (vb (0.0, 0.0, 100.0, 100.0)) []
                  |> Fuaran.withManipulation
                      { Defaults.drawingManipulation with
                          Reset = true }

              Expect.contains (codesOf n184) "FUARAN184" "empty manipulation -> FUARAN184"

              // FUARAN185: invalid stateKey (empty and host.)
              let n185: Node<obj> =
                  Fuaran.drawing "d-185" (vb (0.0, 0.0, 100.0, 100.0)) []
                  |> Fuaran.withManipulation
                      { Defaults.drawingManipulation with
                          X = Some(Defaults.drawingAxisBinding "host.secret") }

              Expect.contains (codesOf n185) "FUARAN185" "host.* stateKey -> FUARAN185"

              // FUARAN186: inverted bounds & zoom <= 0
              let n186: Node<obj> =
                  Fuaran.drawing "d-186" (vb (0.0, 0.0, 100.0, 100.0)) []
                  |> Fuaran.withManipulation
                      { Defaults.drawingManipulation with
                          Zoom =
                              Some
                                  { Defaults.drawingAxisBinding "c.z" with
                                      Min = Some 0.0 } }

              Expect.contains (codesOf n186) "FUARAN186" "zoom min <= 0 -> FUARAN186"

              // FUARAN187: zero sensitivity & non-positive step
              let n187: Node<obj> =
                  Fuaran.drawing "d-187" (vb (0.0, 0.0, 100.0, 100.0)) []
                  |> Fuaran.withManipulation
                      { Defaults.drawingManipulation with
                          X =
                              Some
                                  { Defaults.drawingAxisBinding "c.x" with
                                      Sensitivity = Some 0.0
                                      Step = Some -1.0 } }

              Expect.contains (codesOf n187) "FUARAN187" "zero sensitivity / negative step -> FUARAN187"

              // FUARAN188: duplicate stateKey across channels
              let n188: Node<obj> =
                  Fuaran.drawing "d-188" (vb (0.0, 0.0, 100.0, 100.0)) []
                  |> Fuaran.withManipulation
                      { Defaults.drawingManipulation with
                          X = Some(Defaults.drawingAxisBinding "c.dup")
                          Y = Some(Defaults.drawingAxisBinding "c.dup") }

              Expect.contains (codesOf n188) "FUARAN188" "duplicate stateKey -> FUARAN188"

              // FUARAN189: degenerate viewBox with manipulation
              let n189: Node<obj> =
                  Fuaran.drawing "d-189" (vb (0.0, 0.0, 0.0, 100.0)) []
                  |> Fuaran.withManipulation
                      { Defaults.drawingManipulation with
                          X = Some(Defaults.drawingAxisBinding "c.x") }

              Expect.contains (codesOf n189) "FUARAN189" "degenerate viewBox with manipulation -> FUARAN189"
          } ]
