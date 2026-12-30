module Fuaran.UI.Telemetry.Tests.OpKindTests

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.Telemetry.Abstractions

// ============================================================================
//  OpKind projection — case-name mapping from TreeOp to flat discriminator.
//
//  `OpKind.ofTreeOp` is exhaustive across the ten §4g cases; the build
//  catches an unhandled case via `TreatWarningsAsErrors`. These tests
//  pin the explicit mapping so a future case-rename or case-reorder is
//  caught here too, not just at the apply engine.
// ============================================================================

type private Msg = | Tick

// F# 10 nullness types `box _` as `obj | null`. The boxed payloads handed to
// PropValue.Native / Binding<obj> payloads are always non-null in these tests; wrap via
// `Unchecked.nonNull` to satisfy the non-null obj signature. Same shape as
// Fuaran.UI.Ops.Tests/OpsApplyTests.fs::nn.
let private nn (value: 'T) : obj = box value |> Unchecked.nonNull

let private metric =
    Fuaran.metric
        "k"
        { Defaults.metric with
            Label = TextSource.Literal "x"
            Value = Binding.Static(Some 1.0) }

let private leafChild = metric

[<Tests>]
let tests =
    testList
        "OpKind projection"
        [ test "OpKind.ofTreeOp covers every TreeOp case" {
              let cases: (TreeOp<Msg> * OpKind) list =
                  [ TreeOp.EditNode(NodeId "k", metric.Kind), OpKind.EditNode
                    TreeOp.UpdateProp(NodeId "k", "Label", PropValue.Native(nn "y")), OpKind.UpdateProp
                    TreeOp.ReplaceBinding(NodeId "k", "Source", Binding.Static(Some(nn 2.0))), OpKind.ReplaceBinding
                    TreeOp.UpdateStyle(NodeId "k", Defaults.style), OpKind.UpdateStyle
                    TreeOp.PatchStyle(
                        NodeId "k",
                        { StyleDelta.empty with
                            Tone = Some ToneVariant.Brand }
                    ),
                    OpKind.PatchStyle
                    TreeOp.UpdateState(NodeId "k", Defaults.stateBehaviour<Msg>), OpKind.UpdateState
                    TreeOp.UpdateAccessibility(NodeId "k", Defaults.Accessibility.empty), OpKind.UpdateAccessibility
                    TreeOp.UpdateTooltip(NodeId "k", None), OpKind.UpdateTooltip
                    TreeOp.AppendText(NodeId "k", " more"), OpKind.AppendText
                    TreeOp.InsertChild(NodeId "p", leafChild), OpKind.InsertChild
                    TreeOp.RemoveNode(NodeId "k"), OpKind.RemoveNode
                    TreeOp.MoveNode(NodeId "k", NodeId "p"), OpKind.MoveNode
                    TreeOp.ReorderChildren(NodeId "p", [ NodeId "k" ]), OpKind.ReorderChildren
                    TreeOp.Batch [], OpKind.Batch ]

              for (op, expected) in cases do
                  Expect.equal
                      (OpKind.ofTreeOp op)
                      expected
                      (sprintf "OpKind.ofTreeOp must map %A to %s" op (OpKind.name expected))
          }

          test "OpKind.name renders the canonical discriminator for every case" {
              let pairs =
                  [ OpKind.EditNode, "EditNode"
                    OpKind.UpdateProp, "UpdateProp"
                    OpKind.ReplaceBinding, "ReplaceBinding"
                    OpKind.UpdateStyle, "UpdateStyle"
                    OpKind.PatchStyle, "PatchStyle"
                    OpKind.UpdateState, "UpdateState"
                    OpKind.UpdateAccessibility, "UpdateAccessibility"
                    OpKind.UpdateTooltip, "UpdateTooltip"
                    OpKind.AppendText, "AppendText"
                    OpKind.InsertChild, "InsertChild"
                    OpKind.RemoveNode, "RemoveNode"
                    OpKind.MoveNode, "MoveNode"
                    OpKind.ReorderChildren, "ReorderChildren"
                    OpKind.Batch, "Batch" ]

              for (kind, expected) in pairs do
                  Expect.equal (OpKind.name kind) expected (sprintf "OpKind.name %A" kind)
          }

          // Phase 2044 — `topLevelNodeId` projects from `TreeOp.targets`. The
          // expected column is what its own per-case match answered before, so
          // the projection is pinned as unchanged for every case.
          test "topLevelNodeId is unchanged by projecting from TreeOp.targets, for every case" {
              let cases: (TreeOp<Msg> * string option) list =
                  [ TreeOp.EditNode(NodeId "k", metric.Kind), Some "k"
                    TreeOp.UpdateProp(NodeId "k", "Label", PropValue.Native(nn "y")), Some "k"
                    TreeOp.ReplaceBinding(NodeId "k", "Source", Binding.Static(Some(nn 2.0))), Some "k"
                    TreeOp.UpdateStyle(NodeId "k", Defaults.style), Some "k"
                    TreeOp.PatchStyle(
                        NodeId "k",
                        { StyleDelta.empty with
                            Tone = Some ToneVariant.Brand }
                    ),
                    Some "k"
                    TreeOp.UpdateState(NodeId "k", Defaults.stateBehaviour<Msg>), Some "k"
                    TreeOp.UpdateAccessibility(NodeId "k", Defaults.Accessibility.empty), Some "k"
                    TreeOp.UpdateTooltip(NodeId "k", None), Some "k"
                    TreeOp.AppendText(NodeId "k", " more"), Some "k"
                    TreeOp.InsertChild(NodeId "p", leafChild), Some "p"
                    TreeOp.RemoveNode(NodeId "k"), Some "k"
                    TreeOp.MoveNode(NodeId "k", NodeId "p"), Some "k"
                    TreeOp.ReorderChildren(NodeId "p", [ NodeId "k" ]), Some "p"
                    TreeOp.ReplaceRoot leafChild, Some "k"
                    TreeOp.Batch [ TreeOp.RemoveNode(NodeId "k") ], None
                    TreeOp.Batch [], None ]

              for (op, expected) in cases do
                  Expect.equal (OpApplyTelemetry.topLevelNodeId op) expected (sprintf "topLevelNodeId %A" op)
          }

          test "TreeOp.kindName agrees with the telemetry discriminator for every case" {
              let ops: TreeOp<Msg> list =
                  [ TreeOp.EditNode(NodeId "k", metric.Kind)
                    TreeOp.UpdateProp(NodeId "k", "Label", PropValue.Native(nn "y"))
                    TreeOp.ReplaceBinding(NodeId "k", "Source", Binding.Static(Some(nn 2.0)))
                    TreeOp.UpdateStyle(NodeId "k", Defaults.style)
                    TreeOp.PatchStyle(
                        NodeId "k",
                        { StyleDelta.empty with
                            Tone = Some ToneVariant.Brand }
                    )
                    TreeOp.UpdateState(NodeId "k", Defaults.stateBehaviour<Msg>)
                    TreeOp.UpdateAccessibility(NodeId "k", Defaults.Accessibility.empty)
                    TreeOp.UpdateTooltip(NodeId "k", None)
                    TreeOp.AppendText(NodeId "k", " more")
                    TreeOp.InsertChild(NodeId "p", leafChild)
                    TreeOp.RemoveNode(NodeId "k")
                    TreeOp.MoveNode(NodeId "k", NodeId "p")
                    TreeOp.ReorderChildren(NodeId "p", [ NodeId "k" ])
                    TreeOp.ReplaceRoot leafChild
                    TreeOp.Batch [] ]

              for op in ops do
                  Expect.equal
                      (Fuaran.UI.Ops.TreeOp.kindName op)
                      (OpKind.name (OpKind.ofTreeOp op))
                      (sprintf "kindName %A" op)
          } ]
