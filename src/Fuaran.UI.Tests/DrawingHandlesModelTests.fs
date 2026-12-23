module Fuaran.UI.Tests.DrawingHandlesModelTests

open System
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.DrawingManipulationModel
open Fuaran.UI.Renderer.DrawingHandlesModel

let private vb: ViewBox =
    { MinX = 0.0
      MinY = 0.0
      Width = 100.0
      Height = 64.0 }

let private noMods: KeyModifiers =
    { Shift = false
      Ctrl = false
      Meta = false
      Alt = false }

let private handle2D: DrawingHandle =
    { Id = "pA"
      Label = TextSource.Literal "Point A"
      XStateKey = Some "pt.a.x"
      YStateKey = Some "pt.a.y"
      X = Some 18.0
      Y = Some 20.0
      XBounds = Some { Min = 4.0; Max = 96.0 }
      YBounds = Some { Min = 4.0; Max = 60.0 }
      Step = Some 2.0
      HitRadius = Some 5.0
      XScale = None
      YScale = None }

let private handle1DX: DrawingHandle =
    { Defaults.drawingHandle "hx" (TextSource.Literal "Horizontal guide") with
        XStateKey = Some "guide.x"
        X = Some 25.0
        Y = Some 32.0
        XBounds = Some { Min = 10.0; Max = 90.0 } }

let private handle1DY: DrawingHandle =
    { Defaults.drawingHandle "hy" (TextSource.Literal "Vertical guide") with
        YStateKey = Some "guide.y"
        X = Some 50.0
        Y = Some 16.0 }

let private readMap (m: Map<string, float>) (k: string) : float option = Map.tryFind k m

[<Tests>]
let drawingHandlesModelTests =
    testList
        "DrawingHandlesModel"
        [ test "effectiveXBounds / effectiveYBounds default to viewBox extents" {
              let h =
                  { Defaults.drawingHandle "p0" (TextSource.Literal "Center") with
                      XStateKey = Some "p0.x"
                      YStateKey = Some "p0.y" }

              Expect.equal (effectiveXBounds vb h) (0.0, 100.0) "default X bounds = [minX, minX + width]"
              Expect.equal (effectiveYBounds vb h) (0.0, 64.0) "default Y bounds = [minY, minY + height]"
              Expect.equal (resolveCoords vb (fun _ -> None) h) (50.0, 32.0) "default coords = viewBox center"
          }

          test "resolveCoords reads state, clamps to bounds, and locks unbound 1D axis" {
              let state = Map.ofList [ "pt.a.x", 150.0; "pt.a.y", -10.0; "guide.x", 60.0 ]

              Expect.equal
                  (resolveCoords vb (readMap state) handle2D)
                  (96.0, 4.0)
                  "2D handle clamps out-of-range state values to xBounds/yBounds"

              Expect.equal
                  (resolveCoords vb (readMap state) handle1DX)
                  (60.0, 32.0)
                  "1D X handle reads xStateKey and stays locked at baseline y"
          }

          test "default step and hitRadius derive from max(viewBox.Width, viewBox.Height)" {
              Expect.floatClose Accuracy.high (effectiveStep vb handle1DX) 1.0 "default step = 100 / 100 = 1.0"

              Expect.floatClose
                  Accuracy.high
                  (effectiveHitRadius vb handle1DX)
                  4.0
                  "default hitRadius = 100 * 0.04 = 4.0"

              Expect.floatClose Accuracy.high (effectiveStep vb handle2D) 2.0 "explicit step overrides default"

              Expect.floatClose
                  Accuracy.high
                  (effectiveHitRadius vb handle2D)
                  5.0
                  "explicit hitRadius overrides default"
          }

          test "accessibleHitRadius expands to at least 24x24 CSS px target under small scale" {
              let smallRect: Rect =
                  { Left = 0.0
                    Top = 0.0
                    Width = 100.0
                    Height = 64.0 }

              // scale = 1.0 CSS px / viewBox unit -> 12.0 / 1.0 = 12.0 > baseR (5.0)
              Expect.floatClose
                  Accuracy.high
                  (accessibleHitRadius vb (Some smallRect) handle2D)
                  12.0
                  "expands hit radius to 12 CSS px (24 px diameter) when baseR is smaller"
          }

          test "hitTestViewBox and hitTestClient enforce last-in-list wins on overlapping handles (§4.3)" {
              let h1 =
                  { handle2D with
                      Id = "first"
                      X = Some 50.0
                      Y = Some 32.0
                      HitRadius = Some 6.0 }

              let h2 =
                  { handle2D with
                      Id = "second"
                      XStateKey = Some "pt.b.x"
                      YStateKey = Some "pt.b.y"
                      X = Some 52.0
                      Y = Some 32.0
                      HitRadius = Some 6.0 }

              // Overlap point (51, 32) is within radius 6 of both h1 and h2; h2 is later so h2 wins.
              let hit = hitTestViewBox vb (fun _ -> None) [ h1; h2 ] (51.0, 32.0)
              Expect.equal (hit |> Option.map (fun h -> h.Id)) (Some "second") "last-in-list wins on overlap"

              // Point (45, 32) is within h1 (dist 5 <= 6) but outside h2 (dist 7 > 6); h1 wins.
              let hitFirst = hitTestViewBox vb (fun _ -> None) [ h1; h2 ] (45.0, 32.0)
              Expect.equal (hitFirst |> Option.map (fun h -> h.Id)) (Some "first") "non-overlapping point hits h1"

              // Client coordinates under letterboxed 400x128 rect (scale = 2, rendered 200x128, offsetX = 100).
              let rect: Rect =
                  { Left = 0.0
                    Top = 0.0
                    Width = 400.0
                    Height = 128.0 }

              let hitClient = hitTestClient vb rect (fun _ -> None) [ h1; h2 ] (202.0, 64.0)

              Expect.equal
                  (hitClient |> Option.map (fun h -> h.Id))
                  (Some "second")
                  "letterboxed client hit-test picks h2"
          }

          test "dragUpdates inverts letterboxed client coords, clamps to bounds, and suppresses no-ops" {
              // scale = min(400/100, 128/64) = 2.0; rendered 200x128; offsetX = 100, offsetY = 0.
              let rect: Rect =
                  { Left = 0.0
                    Top = 0.0
                    Width = 400.0
                    Height = 128.0 }

              // clientX = 160 -> vx = (160 - 100) / 2 = 30; clientY = 80 -> vy = 40.
              let updates = dragUpdates vb rect handle2D (160.0, 80.0) (fun _ -> None)
              Expect.equal updates [ "pt.a.x", 30.0; "pt.a.y", 40.0 ] "1:1 viewBox inversion under letterboxing"

              // Drag past upper bounds clamps cleanly to [96, 60].
              let clamped = dragUpdates vb rect handle2D (500.0, 500.0) (fun _ -> None)
              Expect.equal clamped [ "pt.a.x", 96.0; "pt.a.y", 60.0 ] "clamps to xBounds/yBounds"

              // No-op suppression when already at target coordinates.
              let atTarget = Map.ofList [ "pt.a.x", 30.0; "pt.a.y", 40.0 ]
              let noOp = dragUpdates vb rect handle2D (160.0, 80.0) (readMap atTarget)
              Expect.isEmpty noOp "no-op move emits empty updates"

              // 1D handle emits ONLY its bound axis.
              let oneD = dragUpdates vb rect handle1DX (160.0, 80.0) (fun _ -> None)
              Expect.equal oneD [ "guide.x", 30.0 ] "1D X handle writes only xStateKey"
          }

          test "keyIntent supports arrows, Shift 10x, Ctrl 0.1x, Home reset, and never intercepts Tab/Meta/Alt" {
              let state = Map.ofList [ "pt.a.x", 50.0; "pt.a.y", 30.0 ]

              // Step = 2.0 on handle2D
              Expect.equal
                  (keyIntent vb handle2D "ArrowRight" noMods (readMap state))
                  (HandleKeyOutcome.Updates [ "pt.a.x", 52.0 ])
                  "ArrowRight adds 1x step"

              Expect.equal
                  (keyIntent vb handle2D "ArrowLeft" { noMods with Shift = true } (readMap state))
                  (HandleKeyOutcome.Updates [ "pt.a.x", 30.0 ])
                  "Shift+ArrowLeft subtracts 10x step"

              Expect.equal
                  (keyIntent vb handle2D "ArrowDown" { noMods with Ctrl = true } (readMap state))
                  (HandleKeyOutcome.Updates [ "pt.a.y", 30.2 ])
                  "Ctrl+ArrowDown adds 0.1x step"

              Expect.equal
                  (keyIntent vb handle2D "Home" noMods (readMap state))
                  (HandleKeyOutcome.Updates [ "pt.a.x", 18.0; "pt.a.y", 20.0 ])
                  "Home resets bound axes to explicit x/y baseline"

              // 1D handle ignores perpendicular arrows
              Expect.equal
                  (keyIntent vb handle1DX "ArrowUp" noMods (readMap state))
                  HandleKeyOutcome.Unhandled
                  "1D X handle does not intercept ArrowUp"

              // Tab and Meta/Alt chords are never intercepted
              Expect.equal
                  (keyIntent vb handle2D "Tab" noMods (readMap state))
                  HandleKeyOutcome.Unhandled
                  "Tab unhandled"

              Expect.equal
                  (keyIntent vb handle2D "ArrowRight" { noMods with Meta = true } (readMap state))
                  HandleKeyOutcome.Unhandled
                  "Meta+ArrowRight unhandled"

              // Handle with no explicit baseline does not intercept Home
              let noBase =
                  { Defaults.drawingHandle "nb" (TextSource.Literal "No base") with
                      XStateKey = Some "nb.x" }

              Expect.equal
                  (keyIntent vb noBase "Home" noMods (fun _ -> None))
                  HandleKeyOutcome.Unhandled
                  "Home unhandled when no explicit x/y"
          }

          test "ariaAttributes derives exact role-description, valuemin/max/now, valuetext, and keyshortcuts" {
              let a2 = ariaAttributes vb handle2D (18.0, 20.0)
              Expect.equal a2.RoleDescription "2D handle" "2D roledescription"
              Expect.equal a2.ValueMin 4.0 "2D valuemin = xBounds.Min"
              Expect.equal a2.ValueMax 96.0 "2D valuemax = xBounds.Max"
              Expect.equal a2.ValueNow 18.0 "2D valuenow = curX"
              Expect.equal a2.ValueText "x 18, y 20" "2D valuetext"
              Expect.stringContains a2.KeyShortcuts "ArrowLeft" "includes X arrows"
              Expect.stringContains a2.KeyShortcuts "ArrowUp" "includes Y arrows"
              Expect.stringContains a2.KeyShortcuts "Home" "includes Home when baseline set"

              let a1y = ariaAttributes vb handle1DY (50.0, 16.0)
              Expect.equal a1y.RoleDescription "handle" "1D roledescription"
              Expect.equal a1y.ValueMin 0.0 "1D Y valuemin = viewBox.MinY"
              Expect.equal a1y.ValueMax 64.0 "1D Y valuemax = viewBox.MinY + Height"
              Expect.equal a1y.ValueNow 16.0 "1D Y valuenow = curY"
              Expect.equal a1y.ValueText "y 16" "1D Y valuetext"
              Expect.isFalse (a1y.KeyShortcuts.Contains("ArrowLeft")) "1D Y handle advertises no X shortcuts"
              Expect.stringContains a1y.KeyShortcuts "ArrowUp" "1D Y handle advertises Y shortcuts"
          }

          test "updatesToAction emits strictly Action.SetState / Action.Chain" {
              Expect.isNone (updatesToAction<obj> []) "empty updates -> None"

              match updatesToAction<obj> [ "pt.a.x", 42.0 ] with
              | Some(Action.SetState("pt.a.x", Some(JVal.JFloat 42.0), None)) -> ()
              | other -> failtestf "expected single Action.SetState, got %A" other

              match updatesToAction<obj> [ "pt.a.x", 42.0; "pt.a.y", 12.0 ] with
              | Some(Action.Chain [ Action.SetState("pt.a.x", Some(JVal.JFloat 42.0), None)
                                    Action.SetState("pt.a.y", Some(JVal.JFloat 12.0), None) ]) -> ()
              | other -> failtestf "expected Action.Chain of Action.SetState, got %A" other
          }

          test "BindingWalk visits xStateKey, yStateKey, and label TextSource bindings on DrawingSpec.Handles" {
              let h =
                  { Defaults.drawingHandle "p1" (TextSource.Bound(Binding.State("lbl.key", Some "P1"))) with
                      XStateKey = Some "p1.x"
                      YStateKey = Some "p1.y" }

              let tree: Node<obj> =
                  Fuaran.drawingSpec
                      "d-walk"
                      { Defaults.drawing with
                          Handles = [ h ] }

              let facts = BindingWalk.collect tree
              Expect.isTrue (Set.contains "p1.x" facts.StateKeys.Reads) "xStateKey recorded as state read"
              Expect.isTrue (Set.contains "p1.y" facts.StateKeys.Reads) "yStateKey recorded as state read"
              Expect.isTrue (Set.contains "lbl.key" facts.StateKeys.Reads) "handle label TextSource binding recorded"
              Expect.isTrue (Set.contains "p1.x" facts.StateKeys.WriteKeys) "xStateKey recorded as state write"
              Expect.isTrue (Set.contains "p1.y" facts.StateKeys.WriteKeys) "yStateKey recorded as state write"
          }

          test "PreEmitValidate enforces FUARAN190-FUARAN198 across all handle rules and cross-slot collision" {
              let codesOf (spec: DrawingSpec) =
                  let tree: Node<obj> = Fuaran.drawingSpec "d-val" spec

                  let defects =
                      match PreEmitValidate.validate tree with
                      | Ok() -> []
                      | Error ds -> ds

                  defects
                  |> List.map (fun d ->
                      let code, _, _ = PreEmitValidate.describe d
                      code)

              // Valid combined manipulation + handles passes with zero handle errors
              let validSpec =
                  { Defaults.drawing with
                      Manipulation =
                          Some
                              { Defaults.drawingManipulation with
                                  X = Some(Defaults.drawingAxisBinding "canvas.x") }
                      Handles = [ handle2D ] }

              let validCodes =
                  codesOf validSpec |> List.filter (fun c -> c.StartsWith("FUARAN19"))

              Expect.isEmpty validCodes "valid handles + manipulation emits zero FUARAN19x defects"

              // FUARAN190: > 64 handles
              let tooMany =
                  [ 0..64 ]
                  |> List.map (fun i ->
                      { Defaults.drawingHandle (sprintf "h%d" i) (TextSource.Literal(sprintf "H%d" i)) with
                          XStateKey = Some(sprintf "h.%d.x" i) })

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = tooMany })
                  "FUARAN190"
                  "FUARAN190 on 65 handles"

              // FUARAN191: empty id & duplicate id
              let emptyId = { handle2D with Id = "  " }

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = [ emptyId ] })
                  "FUARAN191"
                  "FUARAN191 on empty id"

              let dupId =
                  [ handle2D
                    { handle2D with
                        XStateKey = Some "pt.b.x"
                        YStateKey = Some "pt.b.y" } ]

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = dupId })
                  "FUARAN191"
                  "FUARAN191 on duplicate id"

              // FUARAN192: empty literal label
              let emptyLabel =
                  { handle2D with
                      Label = TextSource.Literal "   " }

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = [ emptyLabel ] })
                  "FUARAN192"
                  "FUARAN192 on empty literal label"

              // FUARAN193: neither xStateKey nor yStateKey
              let noAxis =
                  { handle2D with
                      XStateKey = None
                      YStateKey = None }

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = [ noAxis ] })
                  "FUARAN193"
                  "FUARAN193 on no bound axis"

              // FUARAN194: invalid / host. stateKey
              let hostKey =
                  { handle2D with
                      XStateKey = Some "host.x" }

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = [ hostKey ] })
                  "FUARAN194"
                  "FUARAN194 on host. key"

              // FUARAN195: inverted bounds / coord outside bounds / non-finite
              let invBounds =
                  { handle2D with
                      XBounds = Some { Min = 80.0; Max = 10.0 } }

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = [ invBounds ] })
                  "FUARAN195"
                  "FUARAN195 on inverted bounds"

              let outOfBounds = { handle2D with X = Some 200.0 }

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = [ outOfBounds ] })
                  "FUARAN195"
                  "FUARAN195 on coord out of bounds"

              // FUARAN196: non-positive step / hitRadius
              let badStep = { handle2D with Step = Some 0.0 }

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = [ badStep ] })
                  "FUARAN196"
                  "FUARAN196 on step <= 0"

              let badRadius = { handle2D with HitRadius = Some -1.0 }

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = [ badRadius ] })
                  "FUARAN196"
                  "FUARAN196 on hitRadius <= 0"

              // FUARAN197: duplicate stateKey within handles & cross-slot collision with manipulation
              let sameAxis =
                  { handle2D with
                      YStateKey = Some "pt.a.x" }

              Expect.contains
                  (codesOf
                      { Defaults.drawing with
                          Handles = [ sameAxis ] })
                  "FUARAN197"
                  "FUARAN197 on xStateKey = yStateKey"

              let crossSlot =
                  { Defaults.drawing with
                      Manipulation =
                          Some
                              { Defaults.drawingManipulation with
                                  X = Some(Defaults.drawingAxisBinding "pt.a.x") }
                      Handles = [ handle2D ] }

              Expect.contains (codesOf crossSlot) "FUARAN197" "FUARAN197 on cross-slot manipulation/handles collision"

              // FUARAN198: degenerate viewBox with handles
              let degenVb =
                  { Defaults.drawing with
                      ViewBox =
                          { MinX = 0.0
                            MinY = 0.0
                            Width = 0.0
                            Height = 100.0 }
                      Handles = [ handle2D ] }

              Expect.contains (codesOf degenVb) "FUARAN198" "FUARAN198 on degenerate viewBox"
          } ]
