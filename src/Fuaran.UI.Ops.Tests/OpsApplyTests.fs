module Fuaran.UI.Tests.OpsApply

// ============================================================================
//  Tree-op apply engine acceptance set.
//
//  Each test names the op shape it exercises (happy-path + a negative form
//  that proves the §4d error envelope is correctly populated). The fixture
//  is a small dashboard with two children — a Metric and a Grid — so structural
//  ops have somewhere to insert / remove / reorder, and FieldNotFound has a
//  second node whose kind carries the wrongly-addressed field for the
//  `nodes_with_<field>_field` hint.
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.Ops

type Msg =
    | SelectRow of int
    | DismissBanner

// Renamed from `Row` (fuaran#665): `Fuaran.UI.Types.Row` is now the typed
// wire row, so the fixture's domain row carries its own name.
type ChannelRow = { RowId: int; Channel: string }

// `Node.Id` is a bare string since the 692-694 swap; `idOf` survives as the
// naming seam the assertions read through.
let private idOf (rawId: string) = rawId

// F# 10 nullness types `box _` as `obj | null`. `PropValue.Native` and `Binding<obj>`
// payloads here are always non-null (we control the test input), so wrap the
// boxing in a small helper that asserts non-null via `Unchecked.nonNull`.
let private nn (value: 'T) : obj = box value |> Unchecked.nonNull

let private applyOk (op: TreeOp<Msg>) (tree: Node<Msg>) : Node<Msg> =
    match Apply.apply op tree with
    | Ok updated -> updated
    | Error e -> failtestf "the op was refused: %A" e

let private revenueMetric: Node<Msg> =
    Fuaran.metric
        "revenue-metric"
        { Defaults.metric with
            Label = TextSource.Literal "Revenue"
            Value = binding.query "totalRevenue" (fun (r: {| amount: float |}) -> r.amount)
            Format = format.currency "GBP" }
    |> Node.withTone ToneVariant.Brand

let private channelGrid: Node<Msg> =
    // fuaran#665 — the required `toRow` projection; accessors read the
    // projected `Row` by name.
    Fuaran.grid
        "channel-grid"
        (fun (r: ChannelRow) -> Map.ofList [ "rowId", nn r.RowId; "channel", nn r.Channel ])
        { Defaults.grid<ChannelRow, Msg> with
            Source = binding.query "channelRows" id
            RowKey = (fun r -> defaultArg (Map.tryFind "rowId" r |> Option.map string) "")
            Columns = [ Column.text "Channel" (fun r -> defaultArg (Map.tryFind "channel" r |> Option.map string) "") ]
            OnRowClick =
                Some(fun r ->
                    Action.dispatch (
                        SelectRow(
                            match Map.tryFind "rowId" r with
                            | Some v -> unbox<int> v
                            | None -> 0
                        )
                    )) }

let private dashboard: Node<Msg> =
    Fuaran.dashboard
        "channel-analysis"
        { Defaults.dashboard<Msg> with
            Children = [ revenueMetric; channelGrid ] }

// ─── Nested-path fixtures (Phase 364) ──────────────────────────────────────

let private analysisTabs: Node<Msg> =
    Fuaran.tabs
        "analysis-tabs"
        { Defaults.tabs with
            Children =
                [ Fuaran.markdown "tab-a" "Overview body"
                  Fuaran.markdown "tab-b" "Detail body" ]
            TabHeaders =
                Some
                    [ { Defaults.tabHeader with
                          Label = TextSource.Literal "Overview" }
                      { Defaults.tabHeader with
                          Label = TextSource.Literal "Detail" } ] }

let private signupForm: Node<Msg> =
    Fuaran.form
        "signup-form"
        { Defaults.form with
            Fields =
                [ { Defaults.formField with
                      Id = "name"
                      Label = TextSource.Literal "Name" }
                  { Defaults.formField with
                      Id = "age"
                      Label = TextSource.Literal "Age" } ] }

let private mixChart: Node<Msg> =
    Fuaran.chart
        "mix-chart"
        { Defaults.chart with
            XField = "month"
            YFields = [ "revenue"; "cost" ] }

// Phase 2968 (D57) - the members typed by the message type, on a TYPED tree: each holds an in-process
// message the wire cannot carry, so a write is seen to replace it, or to leave it alone.
let private typedButton: Node<Msg> =
    Fuaran.button
        "save"
        { Defaults.button with
            Label = TextSource.Literal "Save"
            OnClick = Some(Action.dispatch DismissBanner) }

let private typedForm: Node<Msg> =
    Fuaran.form
        "signup"
        { Defaults.form with
            Fields = [ { Defaults.formField with Id = "name" } ]
            OnSubmit = Action.dispatch DismissBanner }

let private typedModal: Node<Msg> =
    Fuaran.modal
        "confirm"
        { Defaults.modal with
            OnDismiss = Some(Action.dispatch DismissBanner) }

/// The `UpdateProp` a wire op spells, at this file's message type; its value stays the wire value it decoded to.
let private wireUpdateProp (json: string) : TreeOp<Msg> =
    match JsonDecode.decodeOp json with
    | Ok(TreeOp.UpdateProp(target, path, value)) -> TreeOp.UpdateProp(target, path, value)
    | other -> failtestf "not a decodable UpdateProp: %A" other

/// Phase 2966 - each accepting `updatePropReachApply` vector at a binding-typed member (the generated
/// table's `Reach.Binding`): its member, its wire tree and its wire value, read from the corpus.
let private bindingMemberVectors () : (string * string * string * string * string) list =
    let root = Fuaran.Tests.CorpusRoot.find ()

    // A vector's tree may nest deeper than the reader's default bound of 64.
    let parse (json: string) =
        System.Text.Json.JsonDocument.Parse(json, System.Text.Json.JsonDocumentOptions(MaxDepth = 1024)).RootElement

    let vectors =
        parse (System.IO.File.ReadAllText(System.IO.Path.Combine(root, "apply", "update-prop-reach-apply.json")))

    [ for v in vectors.GetProperty("vectors").EnumerateArray() do
          let input = v.GetProperty("input")
          let tree = input.GetProperty("tree").GetString() |> string
          let op = parse (input.GetProperty("op").GetString() |> string)
          let kind = (parse tree).GetProperty("kind")
          let kindName = kind.GetProperty("$type").GetString() |> string

          match op.GetProperty("$type").GetString(), op.TryGetProperty("path") with
          | "UpdateProp", (true, path) ->
              let path = path.GetString() |> string

              match Map.tryFind kindName UpdatePropReach.members |> Option.bind (Map.tryFind path) with
              | Some UpdatePropReach.Reach.Binding when
                  v.GetProperty("expected").GetProperty("verdict").GetString() = "accept"
                  ->
                  yield
                      (sprintf "%s.%s" kindName path,
                       tree,
                       op.GetProperty("target").GetString() |> string,
                       path,
                       op.GetProperty("value").GetRawText())
              | _ -> ()
          | _ -> () ]

let private childIdOf (root: Node<Msg>) (index: int) : string =
    match root.Kind with
    | NodeKind.Box(spec) -> idOf spec.Children[index].Id
    | other -> failtestf "Expected Box root, got %A" other

[<Tests>]
let tests =
    testList
        "Fuaran.UI.Ops apply engine"
        [
          // ─── Happy-path structural ops ─────────────────────────────────────

          test "InsertChild appends a Markdown placeholder at the end of the dashboard" {
              let newNode = Fuaran.markdown "footnote" "Updated hourly."

              match Apply.apply (TreeOp.InsertChild(NodeId "channel-analysis", newNode)) dashboard with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.Box(spec) ->
                      Expect.equal spec.Children.Length 3 "Three children after insert"
                      Expect.equal (idOf spec.Children[2].Id) "footnote" "Footnote landed at position 2"
                  | other -> failtestf "Expected Dashboard, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "RemoveNode drops the addressed node from its parent's children" {
              match Apply.apply (TreeOp.RemoveNode(NodeId "channel-grid")) dashboard with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.Box(spec) ->
                      Expect.equal spec.Children.Length 1 "One child after remove"
                      Expect.equal (idOf spec.Children[0].Id) "revenue-metric" "Survivor is the Metric"
                  | other -> failtestf "Expected Dashboard, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "ReorderChildren permutes the dashboard's child list" {
              let newOrder = [ NodeId "channel-grid"; NodeId "revenue-metric" ]

              match Apply.apply (TreeOp.ReorderChildren(NodeId "channel-analysis", newOrder)) dashboard with
              | Ok updated ->
                  Expect.equal (childIdOf updated 0) "channel-grid" "Grid first"
                  Expect.equal (childIdOf updated 1) "revenue-metric" "Metric second"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "MoveNode appends — membership only" {
              // A same-parent move re-appends the target; it no longer carries a
              // position, so "move to head" is the two-op form below.
              match Apply.apply (TreeOp.MoveNode(NodeId "revenue-metric", NodeId "channel-analysis")) dashboard with
              | Ok updated ->
                  Expect.equal (childIdOf updated 0) "channel-grid" "the other child shifts up"
                  Expect.equal (childIdOf updated 1) "revenue-metric" "the moved node is appended"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "repositioning is the move plus a reorder — the two-op form" {
              let op =
                  TreeOp.Batch
                      [ TreeOp.MoveNode(NodeId "channel-grid", NodeId "channel-analysis")
                        TreeOp.ReorderChildren(
                            NodeId "channel-analysis",
                            [ NodeId "channel-grid"; NodeId "revenue-metric" ]
                        ) ]

              match Apply.apply op dashboard with
              | Ok updated ->
                  Expect.equal (childIdOf updated 0) "channel-grid" "Grid moved to head by naming the order"
                  Expect.equal (childIdOf updated 1) "revenue-metric" "Metric demoted"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "ReplaceRoot swaps the entire tree — the only op that changes the root" {
              let replacement = Fuaran.markdown "fresh-root" "A wholly new screen."

              match Apply.apply (TreeOp.ReplaceRoot replacement) dashboard with
              | Ok updated ->
                  Expect.equal (idOf updated.Id) "fresh-root" "the root node id is now the replacement's"

                  match updated.Kind with
                  | NodeKind.Markdown(_) -> ()
                  | other -> failtestf "Expected the replacement Markdown root, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          // ─── Style / State / Edit ──────────────────────────────────────────

          test "UpdateStyle replaces the addressed node's Style block" {
              let newStyle: SemanticStyle =
                  { Defaults.style with
                      Tone = ToneVariant.Warning
                      Weight = StyleWeight.Spacious
                      Emphasis = Emphasis.Loud }

              match Apply.apply (TreeOp.UpdateStyle(NodeId "revenue-metric", newStyle)) dashboard with
              | Ok updated ->
                  match Introspect.findNode (NodeId "revenue-metric") updated with
                  | Some node ->
                      Expect.equal (node.Style |> Option.map _.Tone) (Some ToneVariant.Warning) "Tone updated"
                      Expect.equal (node.Style |> Option.map _.Emphasis) (Some Emphasis.Loud) "Emphasis updated"
                  | None -> failtest "Metric vanished"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "UpdateState wires an OnEmpty placeholder onto the addressed node" {
              let placeholder = Fuaran.markdown "metric-empty" "Loading revenue..."

              let newState: StateBehaviour<Msg> =
                  { OnLoading = None
                    OnEmpty = Some placeholder
                    OnError = None }

              match Apply.apply (TreeOp.UpdateState(NodeId "revenue-metric", newState)) dashboard with
              | Ok updated ->
                  match Introspect.findNode (NodeId "revenue-metric") updated with
                  | Some node ->
                      Expect.isSome (node.State |> Option.bind _.OnEmpty) "OnEmpty wired"
                      Expect.isNone (node.State |> Option.bind _.OnLoading) "OnLoading still none"
                  | None -> failtest "Metric vanished"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "EditNode swaps the addressed node's Kind wholesale, preserving Id" {
              let newKind =
                  NodeKind.Markdown(
                      { Citations = []
                        Text = TextSource.Literal "Replaced" }
                  )

              match Apply.apply (TreeOp.EditNode(NodeId "revenue-metric", newKind)) dashboard with
              | Ok updated ->
                  match Introspect.findNode (NodeId "revenue-metric") updated with
                  | Some node ->
                      Expect.equal (idOf node.Id) "revenue-metric" "Id preserved"

                      match node.Kind with
                      | NodeKind.Markdown(spec) ->
                          match spec.Text with
                          | TextSource.Literal "Replaced" -> ()
                          | other -> failtestf "Expected 'Replaced' literal, got %A" other
                      | other -> failtestf "Expected Markdown, got %A" other
                  | None -> failtest "Node vanished"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          // ─── UpdateProp ────────────────────────────────────────────────────

          test "UpdateProp 'TrendPolarity' on the Metric writes the new polarity via the typed dispatch" {
              let op =
                  TreeOp.UpdateProp(
                      NodeId "revenue-metric",
                      "TrendPolarity",
                      PropValue.Native(nn TrendPolarity.LowerIsBetter)
                  )

              match Apply.apply op dashboard with
              | Ok updated ->
                  match Introspect.findNode (NodeId "revenue-metric") updated with
                  | Some { Kind = NodeKind.Metric(spec) } ->
                      Expect.equal spec.TrendPolarity TrendPolarity.LowerIsBetter "TrendPolarity updated"
                  | _ -> failtest "Metric not found / not Metric"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "UpdateProp 'Columns' on the Metric returns FieldNotFound with nodes_with_columns_field hint" {
              let op =
                  TreeOp.UpdateProp(NodeId "revenue-metric", "Columns", PropValue.Native(nn (List.empty<int>)))

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected FieldNotFound error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.FieldNotFound "Code = FieldNotFound"
                  Expect.equal err.Hint.NodeKind (Some "Metric") "Hint.NodeKind = Metric"

                  Expect.contains err.Hint.AvailableFields "Value" "Source is one of Metric's available fields"

                  match err.Hint.NodesWithField with
                  | Some("Columns", ids) ->
                      Expect.contains ids (NodeId "channel-grid") "Grid offered as alternative target"
                  | other -> failtestf "Expected nodes_with_Columns hint, got %A" other
          }

          // ─── UpdateProp — nested paths (Phase 364) ─────────────────────────

          test "UpdateProp 'Columns[0].Label' renames a grid column as one surgical op" {
              let op =
                  TreeOp.UpdateProp(NodeId "channel-grid", "Columns[0].Label", PropValue.Native(nn "Sales channel"))

              match Apply.apply op dashboard with
              | Ok updated ->
                  match Introspect.findNode (NodeId "channel-grid") updated with
                  | Some { Kind = NodeKind.DataGrid(spec) } ->
                      Expect.equal spec.Columns[0].Label "Sales channel" "Column label renamed"
                  | _ -> failtest "Grid not found / not DataGrid"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "UpdateProp 'Columns[0].Width' writes a typed ColumnWidth" {
              let op =
                  TreeOp.UpdateProp(
                      NodeId "channel-grid",
                      "Columns[0].Width",
                      PropValue.Native(nn (ColumnWidth.Fixed 120))
                  )

              match Apply.apply op dashboard with
              | Ok updated ->
                  match Introspect.findNode (NodeId "channel-grid") updated with
                  | Some { Kind = NodeKind.DataGrid(spec) } ->
                      Expect.equal spec.Columns[0].Width (ColumnWidth.Fixed 120) "Column width updated"
                  | _ -> failtest "Grid not found / not DataGrid"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "UpdateProp 'Columns.0.Label' (dot-numeric segment) returns PathInvalid with the nested patterns" {
              let op =
                  TreeOp.UpdateProp(NodeId "channel-grid", "Columns.0.Label", PropValue.Native(nn "Renamed"))

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected PathInvalid error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.PathInvalid "Code = PathInvalid"

                  Expect.contains err.Hint.AvailableFields "Columns[i].Label" "hint enumerates the nested patterns"
          }

          test "UpdateProp 'Columns.Label' (list segment without index) returns PathInvalid naming the indexed form" {
              let op =
                  TreeOp.UpdateProp(NodeId "channel-grid", "Columns.Label", PropValue.Native(nn "Renamed"))

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected PathInvalid error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.PathInvalid "Code = PathInvalid"
                  Expect.contains err.Hint.AvailableFields "Columns[i].Label" "hint enumerates the nested patterns"

                  match err.Hint.Suggestion with
                  | Some s -> Expect.stringContains s "Columns[i]" "suggestion names the indexed form"
                  | None -> failtest "Expected a suggestion"
          }

          test "UpdateProp 'Columns[#col-1].Label' (reserved id-keyed syntax) returns PathInvalid" {
              let op =
                  TreeOp.UpdateProp(NodeId "channel-grid", "Columns[#col-1].Label", PropValue.Native(nn "Renamed"))

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected PathInvalid error"
              | Error err -> Expect.equal err.Code ApplyErrorCode.PathInvalid "Code = PathInvalid"
          }

          test "UpdateProp 'Columns[5].Label' returns PositionOutOfRange with the valid range" {
              let op =
                  TreeOp.UpdateProp(NodeId "channel-grid", "Columns[5].Label", PropValue.Native(nn "Renamed"))

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected PositionOutOfRange error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.PositionOutOfRange "Code = PositionOutOfRange"

                  match err.Hint.Suggestion with
                  | Some s -> Expect.stringContains s "0 and 0" "suggestion names the valid range"
                  | None -> failtest "Expected a suggestion"
          }

          test "UpdateProp 'Columns[0].Nope' returns FieldNotFound enumerating the sub-paths at the failing segment" {
              let op =
                  TreeOp.UpdateProp(NodeId "channel-grid", "Columns[0].Nope", PropValue.Native(nn "x"))

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected FieldNotFound error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.FieldNotFound "Code = FieldNotFound"

                  Expect.equal
                      err.Hint.AvailableFields
                      [ "Label"; "Format"; "Width"; "Field" ]
                      "sub-paths at the failing segment"
          }

          test "UpdateProp 'Columns[0].Kind' (closure-bearing leaf) returns PathNotSupportedYet" {
              let op =
                  TreeOp.UpdateProp(NodeId "channel-grid", "Columns[0].Kind", PropValue.Native(nn "Text"))

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected PathNotSupportedYet error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.PathNotSupportedYet "Code = PathNotSupportedYet"

                  Expect.contains err.Hint.AvailableFields "Columns[i].Label" "hint carries the nested patterns"
          }

          test "UpdateProp 'TabHeaders[1].Label' renames the second tab header" {
              let op =
                  TreeOp.UpdateProp(
                      NodeId "analysis-tabs",
                      "TabHeaders[1].Label",
                      PropValue.Native(nn (TextSource.Literal "Breakdown"))
                  )

              match Apply.apply op analysisTabs with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.Tabs(spec) ->
                      match spec.TabHeaders with
                      | Some headers ->
                          match headers[1].Label with
                          | TextSource.Literal "Breakdown" -> ()
                          | other -> failtestf "Expected Literal 'Breakdown', got %A" other
                      | None -> failtest "TabHeaders vanished"
                  | other -> failtestf "Expected Tabs, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "UpdateProp 'TabHeaders[0].Disabled' installs the optional bound disabled-state" {
              let op =
                  TreeOp.UpdateProp(
                      NodeId "analysis-tabs",
                      "TabHeaders[0].Disabled",
                      PropValue.Native(nn (Binding.Static(Some true): Binding<bool>))
                  )

              match Apply.apply op analysisTabs with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.Tabs(spec) ->
                      match spec.TabHeaders with
                      | Some [ { Disabled = Some(Binding.Static(Some true)) }; _ ] -> ()
                      | other -> failtestf "Expected first header disabled, got %A" other
                  | other -> failtestf "Expected Tabs, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "UpdateProp 'TabHeaders[0].Label' on a Tabs without headers returns PositionOutOfRange (empty list)" {
              let bareTabs =
                  Fuaran.tabs
                      "bare-tabs"
                      { Defaults.tabs<Msg> with
                          Children = [ Fuaran.markdown "only-tab" "body" ] }

              let op =
                  TreeOp.UpdateProp(
                      NodeId "bare-tabs",
                      "TabHeaders[0].Label",
                      PropValue.Native(nn (TextSource.Literal "X"))
                  )

              match Apply.apply op bareTabs with
              | Ok _ -> failtest "Expected PositionOutOfRange error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.PositionOutOfRange "Code = PositionOutOfRange"
                  Expect.stringContains err.Message "empty" "message names the empty list"
          }

          test "UpdateProp 'Fields[0].Required' flips a form field's required flag" {
              let op =
                  TreeOp.UpdateProp(NodeId "signup-form", "Fields[0].Required", PropValue.Native(nn true))

              match Apply.apply op signupForm with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.Form(spec) ->
                      Expect.isTrue spec.Fields[0].Required "First field now required"
                      Expect.isFalse spec.Fields[1].Required "Second field untouched"
                  | other -> failtestf "Expected Form, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "UpdateProp 'Fields[0].Kind' (closure-bearing leaf) returns PathNotSupportedYet" {
              let op =
                  TreeOp.UpdateProp(NodeId "signup-form", "Fields[0].Kind", PropValue.Native(nn "Text"))

              match Apply.apply op signupForm with
              | Ok _ -> failtest "Expected PathNotSupportedYet error"
              | Error err -> Expect.equal err.Code ApplyErrorCode.PathNotSupportedYet "Code = PathNotSupportedYet"
          }

          test "UpdateProp 'YFields[1]' rewrites an indexed scalar leaf" {
              let op =
                  TreeOp.UpdateProp(NodeId "mix-chart", "YFields[1]", PropValue.Native(nn "profit"))

              match Apply.apply op mixChart with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.Chart(spec) -> Expect.equal spec.YFields [ "revenue"; "profit" ] "Second y-field rewritten"
                  | other -> failtestf "Expected Chart, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "UpdateProp nested path on a kind without a nested surface returns PathNotSupportedYet" {
              let op =
                  TreeOp.UpdateProp(NodeId "revenue-metric", "Label[0].Text", PropValue.Native(nn "x"))

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected PathNotSupportedYet error"
              | Error err -> Expect.equal err.Code ApplyErrorCode.PathNotSupportedYet "Code = PathNotSupportedYet"
          }

          // ─── ReplaceBinding ────────────────────────────────────────────────

          test "ReplaceBinding 'Source' on the Metric swaps in the new typed binding" {
              let newBinding: Binding<obj> = Binding.Static(Some(nn 12345.0))
              let op = TreeOp.ReplaceBinding(NodeId "revenue-metric", "Value", newBinding)

              match Apply.apply op dashboard with
              | Ok updated ->
                  match Introspect.findNode (NodeId "revenue-metric") updated with
                  | Some { Kind = NodeKind.Metric(spec) } ->
                      match spec.Value with
                      | Binding.Static(Some v) -> Expect.equal v 12345.0 "Static value updated"
                      | other -> failtestf "Expected Binding.Static, got %A" other
                  | _ -> failtest "Metric not found"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "ReplaceBinding against an unknown slot returns SlotNotFound with available slots hint" {
              let op =
                  TreeOp.ReplaceBinding(NodeId "revenue-metric", "Bogus", Binding.Static(Some(nn 0.0)))

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected SlotNotFound error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.SlotNotFound "Code = SlotNotFound"
                  Expect.equal err.Hint.NodeKind (Some "Metric") "Hint.NodeKind = Metric"
                  Expect.contains err.Hint.AvailableFields "Value" "Source listed as available slot"
                  Expect.contains err.Hint.AvailableFields "Trend" "Trend listed as available slot"
          }

          // ─── Negative addressing ───────────────────────────────────────────

          test "Op against a missing NodeId returns NodeNotFound with empty hint" {
              let op = TreeOp.UpdateStyle(NodeId "nonexistent", Defaults.style)

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected NodeNotFound error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.NodeNotFound "Code = NodeNotFound"
                  Expect.isNone err.Hint.NodeKind "Hint.NodeKind unset"
                  Expect.isEmpty err.Hint.AvailableFields "No available_fields for unresolved node"
          }

          test "InsertChild under a Display kind returns ChildlessKind" {
              let op =
                  TreeOp.InsertChild(NodeId "revenue-metric", Fuaran.markdown "noop" "ignored")

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected ChildlessKind error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.ChildlessKind "Code = ChildlessKind"
                  Expect.equal err.Hint.NodeKind (Some "Metric") "Hint.NodeKind = Metric"
          }

          test "InsertChild cannot be out of range — it appends" {
              // `PositionOutOfRange` still exists and is still raised, but only by the
              // nested DATA paths (`Columns[i]`, `Fields[i]`): contained collections
              // whose items have no identity keep their ordinals. A structural insert
              // has no position to be wrong about.
              let op =
                  TreeOp.InsertChild(NodeId "channel-analysis", Fuaran.markdown "appended" "lands last")

              match Apply.apply op dashboard with
              | Ok updated -> Expect.equal (childIdOf updated 2) "appended" "appended after the existing two"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "InsertChild with a duplicate NodeId surfaces DuplicateNodeId" {
              // Re-insert the existing Metric under the dashboard.
              let duplicate = revenueMetric
              let op = TreeOp.InsertChild(NodeId "channel-analysis", duplicate)

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected DuplicateNodeId"
              | Error err -> Expect.equal err.Code ApplyErrorCode.DuplicateNodeId "Code = DuplicateNodeId"
          }

          test "InsertChild into an empty-Children Layout at position 0 returns Ok (not List.head exception)" {
              // Regression for an AI-emission crash: the engine threw
              // ArgumentException("The input list was empty") from `List.head`
              // when InsertChild targeted a Layout with zero children. Contract
              // is Result<Node, ApplyError>; exceptions are off-contract.
              let emptyDashboard: Node<Msg> =
                  Fuaran.dashboard
                      "empty-insert-root"
                      { Defaults.dashboard<Msg> with
                          Children = [] }

              let newChild = Fuaran.markdown "first-child" "hello"
              let op = TreeOp.InsertChild(NodeId "empty-insert-root", newChild)

              match Apply.apply op emptyDashboard with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.Box(spec) ->
                      Expect.equal spec.Children.Length 1 "One child after insert"
                      Expect.equal (idOf spec.Children[0].Id) "first-child" "Inserted child landed at position 0"
                  | other -> failtestf "Expected Dashboard, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "InsertChild into empty-Children Layout with id colliding with parent surfaces DuplicateNodeId" {
              // The exact shape from eval prompt `err-001-nodenotfound-typo`:
              // parent_id = child.id = "root", position 0, parent has empty Children.
              // Must produce a structured DuplicateNodeId — never an exception.
              let emptyRoot: Node<Msg> =
                  Fuaran.dashboard
                      "root"
                      { Defaults.dashboard<Msg> with
                          Children = [] }

              let colliding = Fuaran.markdown "root" "collides with parent id"
              let op = TreeOp.InsertChild(NodeId "root", colliding)

              match Apply.apply op emptyRoot with
              | Ok _ -> failtest "Expected DuplicateNodeId"
              | Error err -> Expect.equal err.Code ApplyErrorCode.DuplicateNodeId "Code = DuplicateNodeId"
          }

          test "ReorderChildren of an empty-Children Layout with empty newOrder returns Ok (not List.head exception)" {
              // Regression for the same unsafe-`List.head` pattern that
              // bit InsertChild: when `children` is empty AND `newOrder` is empty,
              // the sort-equality and byId lookups both pass, then `List.head children`
              // throws ArgumentException. Contract is Result<Node, ApplyError>; the
              // no-op reorder of an empty list must be Ok.
              let emptyDashboard: Node<Msg> =
                  Fuaran.dashboard
                      "empty-reorder-root"
                      { Defaults.dashboard<Msg> with
                          Children = [] }

              let op = TreeOp.ReorderChildren(NodeId "empty-reorder-root", [])

              match Apply.apply op emptyDashboard with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.Box(spec) -> Expect.equal spec.Children.Length 0 "Still zero children after no-op reorder"
                  | other -> failtestf "Expected Dashboard, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "RemoveNode targeting the root surfaces KindMismatch with a clarifying suggestion" {
              let op = TreeOp.RemoveNode(NodeId "channel-analysis")

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected KindMismatch"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.KindMismatch "Code = KindMismatch"
                  Expect.isSome err.Hint.Suggestion "Suggestion populated"
          }

          // ─── Batch atomicity ───────────────────────────────────────────────

          test "Batch happy-path applies every inner op in sequence" {
              let ops =
                  [ TreeOp.UpdateStyle(
                        NodeId "revenue-metric",
                        { Defaults.style with
                            Tone = ToneVariant.Brand }
                    )
                    TreeOp.UpdateStyle(
                        NodeId "channel-grid",
                        { Defaults.style with
                            Tone = ToneVariant.Subdued }
                    ) ]

              match Apply.apply (TreeOp.Batch ops) dashboard with
              | Ok updated ->
                  match Introspect.findNode (NodeId "revenue-metric") updated with
                  | Some n -> Expect.equal (n.Style |> Option.map _.Tone) (Some ToneVariant.Brand) "Metric tone updated"
                  | None -> failtest "Metric vanished"

                  match Introspect.findNode (NodeId "channel-grid") updated with
                  | Some n -> Expect.equal (n.Style |> Option.map _.Tone) (Some ToneVariant.Subdued) "Grid tone updated"
                  | None -> failtest "Grid vanished"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "Batch failure aborts at the inner op index without partial mutation" {
              let ops =
                  [ TreeOp.UpdateStyle(
                        NodeId "revenue-metric",
                        { Defaults.style with
                            Tone = ToneVariant.Warning }
                    )
                    TreeOp.UpdateStyle(NodeId "nonexistent-id", Defaults.style) // <- aborts here
                    TreeOp.UpdateStyle(
                        NodeId "channel-grid",
                        { Defaults.style with
                            Tone = ToneVariant.Critical }
                    ) ]

              match Apply.apply (TreeOp.Batch ops) dashboard with
              | Ok _ -> failtest "Expected BatchAborted"
              | Error err ->
                  match err.Code with
                  | ApplyErrorCode.BatchAborted 1 -> ()
                  | other -> failtestf "Expected BatchAborted at index 1, got %A" other

                  // The caller still holds the original `dashboard` reference;
                  // verify it was not mutated through any side channel.
                  match Introspect.findNode (NodeId "revenue-metric") dashboard with
                  | Some n ->
                      Expect.equal
                          (n.Style |> Option.map _.Tone |> Option.defaultValue ToneVariant.Default)
                          ToneVariant.Brand
                          "Metric tone unchanged after batch failure"
                  | None -> failtest "Metric vanished from original"
          }

          // ─── Feliz-parity additive shapes ───────────────────────

          test "UpdateProp 'Wrap' on a Stack flips the additive boolean field" {
              let stackNode: Node<Msg> =
                  Fuaran.stack
                      "chip-strip"
                      { Defaults.stack<Msg> with
                          Orientation = Orientation.Horizontal
                          Children = [] }

              let op = TreeOp.UpdateProp(NodeId "chip-strip", "Wrap", PropValue.Native(nn true))

              match Apply.apply op stackNode with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.Box(spec) ->
                      match spec.Layout with
                      | BoxLayout.Flex(_, wrap, _) -> Expect.equal wrap true "Wrap flipped to true"
                      | other -> failtestf "Expected BoxLayout.Flex, got %A" other
                  | other -> failtestf "Expected Box, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "UpdateProp 'Level' on a Heading swaps in the int value and UpdateStyle updates Role" {
              let headingNode: Node<Msg> =
                  Fuaran.heading
                      "tax-year-banner"
                      { Defaults.heading with
                          Text = TextSource.Literal "Tax year 2025/26" }

              let op =
                  TreeOp.UpdateProp(NodeId "tax-year-banner", "Level", PropValue.Native(nn 3))

              match Apply.apply op headingNode with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.Heading(spec) -> Expect.equal spec.Level 3 "Level updated to 3"
                  | other -> failtestf "Expected Heading, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err

              let styleOp =
                  TreeOp.UpdateStyle(
                      NodeId "tax-year-banner",
                      { Defaults.style with
                          Role = StyleRole.Eyebrow }
                  )

              match Apply.apply styleOp headingNode with
              | Ok updated ->
                  Expect.equal (updated.Style |> Option.map _.Role) (Some StyleRole.Eyebrow) "Role updated to Eyebrow"
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "Apply engine reports LabelValueRow's available fields when an unknown field is addressed" {
              let row: Node<Msg> =
                  Fuaran.labelValueRow
                      "row-take-home"
                      { Defaults.labelValueRow with
                          Label = TextSource.Literal "Take-home"
                          Value = binding.``static`` 32500.0
                          Format = format.currency "GBP" }
                  |> Node.withEmphasis Emphasis.Loud

              let op =
                  TreeOp.UpdateProp(NodeId "row-take-home", "BogusField", PropValue.Native(nn 0))

              match Apply.apply op row with
              | Ok _ -> failtest "Expected FieldNotFound error"
              | Error err ->
                  Expect.equal err.Code ApplyErrorCode.FieldNotFound "Code = FieldNotFound"
                  Expect.equal err.Hint.NodeKind (Some "LabelValueRow") "Hint.NodeKind = LabelValueRow"
                  Expect.contains err.Hint.AvailableFields "Label" "Label listed"
                  Expect.contains err.Hint.AvailableFields "Value" "Source listed"
                  Expect.contains err.Hint.AvailableFields "Format" "Format listed"
                  Expect.contains err.Hint.AvailableFields "Help" "Help listed"
          }

          test "ReplaceBinding 'Source' on a LabelValueRow swaps in a typed Binding<float>" {
              let row: Node<Msg> =
                  Fuaran.labelValueRow
                      "row-income"
                      { Defaults.labelValueRow with
                          Label = TextSource.Literal "Income"
                          Value = binding.``static`` 50000.0 }

              let newBinding: Binding<obj> = Binding.Static(Some(nn 62500.0))
              let op = TreeOp.ReplaceBinding(NodeId "row-income", "Value", newBinding)

              match Apply.apply op row with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.LabelValueRow(spec) ->
                      match spec.Value with
                      | Binding.Static(Some v) -> Expect.equal v 62500.0 "Static binding updated"
                      | other -> failtestf "Expected Binding.Static, got %A" other
                  | other -> failtestf "Expected LabelValueRow, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "InsertChild under a SummaryList appends a LabelValueRow at the addressed position" {
              let summaryList: Node<Msg> =
                  Fuaran.summaryList
                      "summary-list"
                      { Defaults.summaryList<Msg> with
                          Heading = Some(TextSource.Literal "Breakdown")
                          Children =
                              [ Fuaran.labelValueRow
                                    "row-a"
                                    { Defaults.labelValueRow with
                                        Label = TextSource.Literal "A"
                                        Value = binding.``static`` 1.0 } ] }

              let extraRow =
                  Fuaran.labelValueRow
                      "row-b"
                      { Defaults.labelValueRow with
                          Label = TextSource.Literal "B"
                          Value = binding.``static`` 2.0 }

              match Apply.apply (TreeOp.InsertChild(NodeId "summary-list", extraRow)) summaryList with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.SummaryList(spec) ->
                      Expect.equal spec.Children.Length 2 "Two rows after insert"
                      Expect.equal (idOf spec.Children[1].Id) "row-b" "Row B appended"
                  | other -> failtestf "Expected SummaryList, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          test "UpdateProp 'Heading' on a SummaryList swaps the optional section heading" {
              let summaryList: Node<Msg> =
                  Fuaran.summaryList
                      "summary-list"
                      { Defaults.summaryList<Msg> with
                          Heading = None }

              let op =
                  TreeOp.UpdateProp(
                      NodeId "summary-list",
                      "Heading",
                      PropValue.Native(nn (Some(TextSource.Literal "Income")))
                  )

              match Apply.apply op summaryList with
              | Ok updated ->
                  match updated.Kind with
                  | NodeKind.SummaryList(spec) ->
                      match spec.Heading with
                      | Some(TextSource.Literal "Income") -> ()
                      | other -> failtestf "Expected Some Literal 'Income', got %A" other
                  | other -> failtestf "Expected SummaryList, got %A" other
              | Error err -> failtestf "Expected Ok, got Error %A" err
          }

          // ─── ErrorRender JSON envelope ─────────────────────────────────────

          test "ErrorRender.render produces a §4d-shaped JSON envelope with op + error + hint" {
              let op =
                  TreeOp.UpdateProp(NodeId "revenue-metric", "Columns", PropValue.Native(nn (List.empty<int>)))

              match Apply.apply op dashboard with
              | Ok _ -> failtest "Expected error, got Ok"
              | Error err ->
                  let json = ErrorRender.render op err
                  Expect.stringContains json "\"op\"" "Has op key"
                  Expect.stringContains json "\"kind\":\"UpdateProp\"" "Op kind echoed"
                  Expect.stringContains json "\"path\":\"Columns\"" "Op path echoed"
                  Expect.stringContains json "\"code\":\"FieldNotFound\"" "Error code present"
                  Expect.stringContains json "\"node_kind\":\"Metric\"" "Hint node_kind"
                  Expect.stringContains json "\"available_fields\"" "Available fields enumerated"
                  Expect.stringContains json "\"nodes_with_columns_field\"" "Dynamic field-search key present"
          }
          // Phase 2527 — the two trait ops.
          test "UpdateAccessibility replaces the whole trait, and an empty record removes it" {
              let described =
                  { Defaults.Accessibility.empty with
                      DescribedBy = Some "help-1" }

              let labelled =
                  { Defaults.Accessibility.empty with
                      LabelledBy = Some "heading-1" }

              let target = NodeId revenueMetric.Id

              let once = applyOk (TreeOp.UpdateAccessibility(target, described)) revenueMetric

              Expect.equal (once.Accessibility |> Option.bind _.DescribedBy) (Some "help-1") "the trait is set"

              let twice = applyOk (TreeOp.UpdateAccessibility(target, labelled)) once

              Expect.equal
                  (twice.Accessibility |> Option.map (fun a -> a.LabelledBy, a.DescribedBy))
                  (Some(Some "heading-1", None))
                  "the record replaces, it does not merge"

              let cleared =
                  applyOk (TreeOp.UpdateAccessibility(target, Defaults.Accessibility.empty)) twice

              Expect.isNone cleared.Accessibility "a record setting no field stores as the absent trait"
              Expect.isTrue (Option.isNone cleared.Tooltip) "the op writes no other slot"
          }

          test "UpdateTooltip sets and clears the trait" {
              let target = NodeId revenueMetric.Id
              let hint = TextSource.Literal "Updated nightly."

              let set = applyOk (TreeOp.UpdateTooltip(target, Some hint)) revenueMetric
              Expect.isTrue set.Tooltip.IsSome "the tooltip is set"

              let cleared = applyOk (TreeOp.UpdateTooltip(target, None)) set
              Expect.isNone cleared.Tooltip "None clears it"
          }

          test "an unknown target is NodeNotFound on both trait ops" {
              for op in
                  [ TreeOp.UpdateAccessibility(NodeId "ghost", Defaults.Accessibility.empty)
                    TreeOp.UpdateTooltip(NodeId "ghost", None) ] do
                  match Apply.apply op revenueMetric with
                  | Error e -> Expect.equal e.Code ApplyErrorCode.NodeNotFound "the code"
                  | Ok _ -> failtest "an unknown target applied"
          }

          test "AppendText appends to literal Text and Markdown nodes and preserves citations (Phase 2537)" {
              let textNode: Node<Msg> = Fuaran.text "reply-text" "Hello"

              let textAfter =
                  applyOk (TreeOp.AppendText(NodeId "reply-text", " world")) textNode
                  |> applyOk (TreeOp.AppendText(NodeId "reply-text", ""))
                  |> applyOk (TreeOp.AppendText(NodeId "reply-text", "!"))

              match textAfter.Kind with
              | NodeKind.Text { Text = TextSource.Literal s } -> Expect.equal s "Hello world!" "Text appended"
              | other -> failtestf "expected literal Text, got %A" other

              let citedMd: Node<Msg> =
                  Fuaran.markdownSpec
                      "reply-md"
                      { Text = TextSource.Literal "Answer"
                        Citations =
                          [ { Name = "src-1"
                              Reference = "doc-1"
                              Label = Some(TextSource.Literal "Source 1") } ] }

              let mdAfter = applyOk (TreeOp.AppendText(NodeId "reply-md", " **bold**")) citedMd

              match mdAfter.Kind with
              | NodeKind.Markdown { Text = TextSource.Literal s
                                    Citations = cites } ->
                  Expect.equal s "Answer **bold**" "Markdown appended"
                  Expect.equal cites.Length 1 "Citations preserved"
              | other -> failtestf "expected literal Markdown, got %A" other
          }

          test "AppendText refuses non-text kinds, non-literal text sources, and missing targets (Phase 2537)" {
              let nonTextNodes: (string * Node<Msg>) list =
                  [ "Metric", revenueMetric
                    "Heading",
                    Fuaran.heading
                        "h"
                        { Defaults.heading with
                            Text = TextSource.Literal "Title" }
                    "Badge",
                    Fuaran.badge
                        "b"
                        { Defaults.badge with
                            Label = TextSource.Literal "New" }
                    "Box", Fuaran.box "box" Defaults.box<Msg> ]

              for label, node in nonTextNodes do
                  match Apply.apply (TreeOp.AppendText(NodeId node.Id, "x")) node with
                  | Error e ->
                      Expect.equal e.Code ApplyErrorCode.KindMismatch $"{label} refused with KindMismatch"
                      Expect.equal e.Hint.NodeKind (Some label) $"{label} hint names kind"
                  | Ok _ -> failtestf "AppendText should refuse %s" label

              let nonLiteralNodes: Node<Msg> list =
                  [ Fuaran.textSpec "t-i18n" { Text = TextSource.I18n("k", Map.empty) }
                    Fuaran.markdownSpec
                        "m-bound"
                        { Defaults.markdown with
                            Text = TextSource.Bound(Binding.State("s", None)) } ]

              for node in nonLiteralNodes do
                  match Apply.apply (TreeOp.AppendText(NodeId node.Id, "x")) node with
                  | Error e -> Expect.equal e.Code ApplyErrorCode.KindMismatch $"{node.Id} non-literal refused"
                  | Ok _ -> failtestf "AppendText should refuse non-literal %s" node.Id

              match Apply.apply (TreeOp.AppendText(NodeId "ghost", "x")) revenueMetric with
              | Error e -> Expect.equal e.Code ApplyErrorCode.NodeNotFound "missing target is NodeNotFound"
              | Ok _ -> failtest "missing target applied"
          }

          test "ErrorRender.render writes the canonical escape, the same bytes on every compile target" {
              // Phase 2064 — one implementation over `JVal`. The .NET writer used
              // to escape `<` as `\u003C` and non-ASCII as `\uXXXX` while the
              // Fable builder wrote both raw; the canonical escape writes them raw
              // and spells a control character `\u00xx` on both.
              let op = TreeOp.RemoveNode(NodeId "a<b")

              let err =
                  { Code = ApplyErrorCode.NodeNotFound
                    Message = "x < y\n\"q\" é"
                    Hint = ApplyHint.empty }

              Expect.equal
                  (ErrorRender.render op err)
                  "{\"op\":{\"kind\":\"RemoveNode\",\"id\":\"a<b\"},\"error\":{\"code\":\"NodeNotFound\",\"message\":\"x < y\\u000a\\\"q\\\" é\",\"hint\":{}}}"
                  "the §4d envelope in authored key order under the canonical escape"
          }

          // ─── Phase 2968 — a member typed by the message type (D57) ────────────

          test "on a typed tree, a wire action holding no message replaces the in-process one" {
              let op =
                  wireUpdateProp
                      """{"$type":"UpdateProp","path":"OnClick","target":"save","value":{"$type":"Navigate","route":"/docs"}}"""

              match (applyOk op typedButton).Kind with
              | NodeKind.Button spec ->
                  match spec.OnClick with
                  | Some(Action.Navigate(TextSource.Literal "/docs", _)) -> ()
                  | other -> failtestf "OnClick is %A" other
              | other -> failtestf "Expected Button, got %A" other
          }

          test "on a typed tree, a wire action holding an in-process message is refused with KindMismatch" {
              // The wire carries a message position only as its placeholder, which `Msg` cannot hold.
              for node, path, value in
                  [ typedButton, "OnClick", """{"$type":"Dispatch"}"""
                    typedForm, "OnSubmit", """{"$type":"Call","endpoint":"/api/x","onResult":"<closure>"}"""
                    typedModal, "OnDismiss", """{"$type":"Chain","ops":[{"$type":"Dispatch"}]}""" ] do
                  let op =
                      wireUpdateProp (
                          sprintf """{"$type":"UpdateProp","path":"%s","target":"%s","value":%s}""" path node.Id value
                      )

                  match Apply.apply op node with
                  | Error e ->
                      Expect.equal e.Code ApplyErrorCode.KindMismatch (sprintf "%s is refused" path)
                      Expect.stringContains e.Message "in-process message" "the refusal names why"
                  | Ok _ -> failtestf "%s applied a message this tree cannot hold" path
          }

          test "on a typed tree, an in-process action is written as it is" {
              let typed = Action.dispatch (SelectRow 3)

              let op =
                  TreeOp.UpdateProp(NodeId "save", "OnClick", PropValue.Native(nn (Some typed)))

              match (applyOk op typedButton).Kind with
              | NodeKind.Button spec ->
                  match spec.OnClick with
                  | Some actual ->
                      Expect.isTrue (obj.ReferenceEquals(actual, typed)) "the typed value itself is written"
                  | None -> failtest "Expected Some action on Button.OnClick"
              | other -> failtestf "Expected Button, got %A" other
          }

          test "on a typed tree, a list member is written with inert handlers and the node's other members kept" {
              let op =
                  wireUpdateProp
                      """{"$type":"UpdateProp","path":"Fields","target":"signup","value":[{"id":"email","kind":{"$type":"Text","onChange":"<closure>"},"label":"Email"}]}"""

              match (applyOk op typedForm).Kind with
              | NodeKind.Form spec ->
                  match spec.Fields with
                  | [ { Id = "email"
                        Kind = FormFieldKind.Text(_, Some onChange) } ] ->
                      match onChange (Fuaran.Core.JVal.JStr "x") with
                      | Action.Chain [] -> ()
                      | other -> failtestf "the decoded handler raised %A" other
                  | other -> failtestf "Fields are %A" other

                  match spec.OnSubmit with
                  | Action.Chain _
                  | Action.Navigate _ -> failtest "OnSubmit was rewritten"
                  | _ -> ()
              | other -> failtestf "Expected Form, got %A" other

              let cleared =
                  applyOk
                      (wireUpdateProp """{"$type":"UpdateProp","path":"Columns","target":"channel-grid","value":[]}""")
                      channelGrid

              match cleared.Kind with
              | NodeKind.DataGrid spec -> Expect.isEmpty spec.Columns "Columns is written"
              | other -> failtestf "Expected DataGrid, got %A" other
          }

          test "on the wire-decoded tree, an action holding a message is written as its placeholder" {
              let tree =
                  """{"id":"save","kind":{"$type":"Button","label":"Save","onClick":{"$type":"Chain","ops":[]}}}"""

              let op =
                  """{"$type":"UpdateProp","path":"OnClick","target":"save","value":{"$type":"Dispatch"}}"""

              match JsonDecode.decodeNodeObj tree, JsonDecode.decodeOp op with
              | Ok root, Ok op ->
                  match Apply.apply op root with
                  | Ok applied ->
                      Expect.equal
                          (Fuaran.UI.OpStream.Abstractions.CanonicalJson.encodeNode applied)
                          """{"id":"save","kind":{"$type":"Button","label":"Save","onClick":{"$type":"Dispatch"}}}"""
                          "the same tree every host writes"
                  | Error e -> failtestf "refused: %A" e
              | other -> failtestf "the fixture does not decode: %A" other
          }

          // ─── Phase 2966 — UpdateProp at a binding-typed member is ReplaceBinding at that slot ──

          test "at a binding-typed member, an in-process binding of the member's type is written as it is" {
              let typed: Binding<float> = Binding.State("probe.native", None)

              let op =
                  TreeOp.UpdateProp(NodeId "revenue-metric", "Value", PropValue.Native(nn typed))

              match (applyOk op revenueMetric).Kind with
              | NodeKind.Metric spec ->
                  Expect.isTrue (obj.ReferenceEquals(spec.Value, typed)) "the typed binding itself is written"
              | other -> failtestf "Expected Metric, got %A" other

              let mistyped =
                  TreeOp.UpdateProp(NodeId "revenue-metric", "Value", PropValue.Native(nn System.Guid.Empty))

              match Apply.apply mistyped revenueMetric with
              | Error e -> Expect.equal e.Code ApplyErrorCode.KindMismatch "a value no binding reads is refused"
              | Ok _ -> failtest "a Guid was written as a binding"
          }

          test "at each of the 29 binding-typed members, UpdateProp and ReplaceBinding write the same tree" {
              let bindingMembers =
                  [ for KeyValue(kind, ms) in UpdatePropReach.members do
                        for KeyValue(m, reach) in ms do
                            if reach = UpdatePropReach.Reach.Binding then
                                yield sprintf "%s.%s" kind m ]
                  |> Set.ofList

              let vectors = bindingMemberVectors ()

              Expect.equal bindingMembers.Count 29 "the table marks 29 binding-typed members"

              Expect.equal
                  (vectors |> List.map (fun (m, _, _, _, _) -> m) |> Set.ofList)
                  bindingMembers
                  "the corpus carries an accepting vector at every one"

              // The corpus value (a scalar `Static` or a `State` binding), and a `State` binding at every member.
              let state = """{"$type":"State","key":"probe.equivalence"}"""

              let failures =
                  [ for (memberName, tree, target, path, value) in vectors do
                        for v in [ value; state ] do
                            let applyWire (op: string) =
                                match JsonDecode.decodeNodeObj tree, JsonDecode.decodeOp op with
                                | Ok root, Ok op ->
                                    Apply.apply op root
                                    |> Result.map Fuaran.UI.OpStream.Abstractions.CanonicalJson.encodeNode
                                    |> Result.mapError (fun e -> e.Code)
                                | other -> failtestf "%s: the fixture does not decode: %A" memberName other

                            let updated =
                                applyWire (
                                    sprintf
                                        """{"$type":"UpdateProp","path":"%s","target":"%s","value":%s}"""
                                        path
                                        target
                                        v
                                )

                            let replaced =
                                applyWire (
                                    sprintf
                                        """{"$type":"ReplaceBinding","binding":%s,"slot":"%s","target":"%s"}"""
                                        v
                                        path
                                        target
                                )

                            match updated, replaced with
                            | Ok u, Ok r when u = r -> ()
                            | _ ->
                                yield
                                    sprintf "%s with %s: UpdateProp %A, ReplaceBinding %A" memberName v updated replaced ]

              if not failures.IsEmpty then
                  failtestf
                      "UpdateProp does not apply as ReplaceBinding at %d case(s):
%s"
                      failures.Length
                      (String.concat
                          "
"
                          failures)
          } ]

// ─── Phase 2552 — the page rules hold on the apply path ─────────────────────

/// A stored page: a metric and a chart, each on its own request.
let private pageJson =
    """{"kind":"pageDocument","version":1,"tree":{"id":"page","kind":{"$type":"Box","children":[{"id":"revenue-today","kind":{"$type":"Metric","label":"Revenue today","value":{"$type":"Query","name":"revenue-today"}}},{"id":"revenue-trend","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Query","name":"revenue-by-store"},"title":"Revenue by store","xField":"day","yFields":["revenue"]}}],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}},"requests":{"revenue-today":{"kind":"presentation","payload":{"metrics":["revenue"],"tableId":"sales.store"}},"revenue-by-store":{"kind":"presentation","payload":{"metrics":["revenue"],"tableId":"sales.store"}}},"provenance":{"author":"team-admin","at":"2026-10-30T09:00:00Z"}}"""

let private pageOf (json: string) : PageDocument =
    match PageDocument.decode json with
    | Ok doc -> doc
    | Error r -> failtestf "authored page refused: %A" r

let private wireOp (json: string) : TreeOp<obj> =
    match JsonDecode.decodeOp json with
    | Ok op -> op
    | Error e -> failtestf "authored op refused: %A" e

let private insertInlineChart =
    """{"$type":"InsertChild","child":{"id":"inline-chart","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Static","value":[{"day":"Mon","revenue":10}]},"xField":"day","yFields":["revenue"]}},"parentId":"page"}"""

let private metricOnStatic =
    """{"$type":"ReplaceBinding","binding":{"$type":"Static","value":5},"slot":"Value","target":"revenue-today"}"""

let private metricOnState =
    """{"$type":"ReplaceBinding","binding":{"$type":"State","key":"total"},"slot":"Value","target":"revenue-today"}"""

let private removeMetric = """{"$type":"RemoveNode","target":"revenue-today"}"""

let private retitle =
    """{"$type":"UpdateProp","path":"Title","target":"revenue-trend","value":"Revenue"}"""

/// (rule, node, slot, key) of each breach, the shape the assertions read.
let private shapeOf (breaches: Apply.PageRuleBreach list) =
    breaches
    |> List.map (fun b -> Apply.PageRule.name b.Rule, b.NodeId, b.Slot, b.Key)

let private refusedBy (ops: string list) : int * Apply.PageRuleBreach list =
    let doc = pageOf pageJson
    let before = PageDocument.encode doc

    match Apply.PageDocument.applyOps (ops |> List.map wireOp) doc with
    | Error(Apply.PageApplyRefusal.RulesBroken(index, breaches)) ->
        Expect.equal (PageDocument.encode doc) before "the document is byte-unchanged"
        index, breaches
    | other -> failtestf "expected the page rules to refuse, got %A" other

[<Literal>]
let private PageGeneratedBegin =
    "<!-- BEGIN GENERATED: Apply.PageRule — do not edit by hand -->"

[<Literal>]
let private PageGeneratedEnd = "<!-- END GENERATED: Apply.PageRule -->"

/// The `docs/ERROR_CODES.md` block for the page apply path, from the rule table.
let private pageRuleMarkdown () : string =
    [ yield "| Code | Rule | Repair hint (`error.hint.suggestion`) |"
      yield "|---|---|---|"
      for rule in Apply.PageRule.all do
          yield
              sprintf
                  "| **`%s`** | %s | %s |"
                  (Apply.PageRule.name rule)
                  (Apply.PageRule.source rule)
                  (Apply.PageRule.hint rule) ]
    |> String.concat "\n"

[<Tests>]
let pageApplyTests =
    testList
        "Phase 2552 - the page rules hold on the apply path"
        [ test "an op giving a chart inline rows is refused by name" {
              Expect.equal
                  (refusedBy [ insertInlineChart ] |> fun (i, b) -> i, shapeOf b)
                  (0, [ "PageInlineRows", Some "inline-chart", Some "source", None ])
                  "FUARAN167 at the inserted chart"
          }

          test "an op pointing a metric at a static source is refused, and so is the request it leaves unnamed" {
              Expect.equal
                  (refusedBy [ metricOnStatic ] |> fun (i, b) -> i, shapeOf b)
                  (0,
                   [ "PageInlineRows", Some "revenue-today", Some "value", None
                     "UnnamedRequest", None, None, Some "revenue-today" ])
                  "the page rule first, then the binding rule"
          }

          test "an op pointing a metric at state is refused as a source that names no request" {
              Expect.equal
                  (refusedBy [ metricOnState ] |> fun (i, b) -> i, shapeOf b)
                  (0,
                   [ "PageSourceNotRequest", Some "revenue-today", Some "value", None
                     "UnnamedRequest", None, None, Some "revenue-today" ])
                  "FUARAN166"
          }

          test "a RemoveNode that leaves a request unnamed is refused" {
              Expect.equal
                  (refusedBy [ removeMetric ] |> fun (i, b) -> i, shapeOf b)
                  (0, [ "UnnamedRequest", None, None, Some "revenue-today" ])
                  "the sidecar invariant holds at apply"
          }

          test "the refusal names the op that broke the rule, and the ops before it are not applied either" {
              let index, breaches = refusedBy [ retitle; insertInlineChart ]
              Expect.equal index 1 "the second op"
              Expect.equal (shapeOf breaches |> List.map (fun (r, _, _, _) -> r)) [ "PageInlineRows" ] "by name"
          }

          test "an op the engine refuses is refused with the engine's error, at its index" {
              match
                  Apply.PageDocument.applyOps
                      [ wireOp retitle; wireOp """{"$type":"RemoveNode","target":"nope"}""" ]
                      (pageOf pageJson)
              with
              | Error(Apply.PageApplyRefusal.OpRefused(1, e)) ->
                  Expect.equal e.Code ApplyErrorCode.NodeNotFound "NodeNotFound"
              | other -> failtestf "expected the engine's refusal, got %A" other
          }

          test "an op that keeps the page whole applies, and the sidecar and provenance are carried" {
              let doc = pageOf pageJson

              match Apply.PageDocument.applyOps [ wireOp retitle ] doc with
              | Ok applied ->
                  Expect.equal applied.Requests doc.Requests "sidecar"
                  Expect.equal applied.Provenance doc.Provenance "provenance"

                  Expect.stringContains (PageDocument.encode applied) "\"title\":\"Revenue\"" "the op applied"
              | Error r -> failtestf "a whole page was refused: %A" r
          }

          test "a page that already breaks a rule is refused before any op applies" {
              let inline' =
                  pageOf (
                      pageJson
                          .Replace(
                              "{\"$type\":\"Query\",\"name\":\"revenue-by-store\"}",
                              "{\"$type\":\"Static\",\"value\":[{\"day\":\"Mon\",\"revenue\":1}]}"
                          )
                          .Replace(
                              ",\"revenue-by-store\":{\"kind\":\"presentation\",\"payload\":{\"metrics\":[\"revenue\"],\"tableId\":\"sales.store\"}}",
                              ""
                          )
                  )

              match Apply.PageDocument.applyOps [ wireOp retitle ] inline' with
              | Error(Apply.PageApplyRefusal.PageInvalid breaches) ->
                  Expect.equal
                      (shapeOf breaches)
                      [ "PageInlineRows", Some "revenue-trend", Some "source", None ]
                      "named"
              | other -> failtestf "expected the page to be refused, got %A" other
          }

          test "a tree that is not a page applies exactly as before" {
              let doc = pageOf pageJson

              match Apply.apply (wireOp insertInlineChart) doc.Tree with
              | Ok tree ->
                  Expect.equal
                      (List.length (Fuaran.UI.NodeChildren.children Fuaran.UI.NodeChildren.Reach.keyed tree))
                      3
                      "inserted"
              | Error e -> failtestf "the ordinary apply refused: %A" e
          }

          test "a breach renders as the §4d envelope, its code the rule and its hint the repair" {
              let _, breaches = refusedBy [ metricOnState ]

              Expect.equal
                  (ErrorRender.renderPageBreach (wireOp metricOnState) breaches.Head)
                  ("{\"op\":{\"kind\":\"ReplaceBinding\",\"id\":\"revenue-today\",\"slot\":\"Value\"},\"error\":{\"code\":\"PageSourceNotRequest\",\"message\":\""
                   + breaches.Head.Message
                   + "\",\"hint\":{\"node_kind\":\"Metric\",\"suggestion\":\""
                   + Apply.PageRule.hint Apply.PageRule.PageSourceNotRequest
                   + "\"}}}")
                  "the envelope"

              for rule in Apply.PageRule.all do
                  Expect.stringStarts
                      (Apply.PageRule.hint rule)
                      (Apply.PageRule.name rule + " (")
                      "the hint names the rule"
          }

          test "docs/ERROR_CODES.md carries the page apply codes as the table generates them" {
              let path =
                  match Fuaran.Tests.CorpusRoot.tryRepoRoot () with
                  | Some root -> System.IO.Path.Combine(root, "docs", "ERROR_CODES.md")
                  | None -> failtestf "the repo root was not found walking up from %s" System.AppContext.BaseDirectory

              let text = System.IO.File.ReadAllText path
              let first = text.IndexOf PageGeneratedBegin
              let last = text.IndexOf PageGeneratedEnd
              Expect.isTrue (first >= 0 && last > first) "the generated block is present"
              let expected = PageGeneratedBegin + "\n\n" + pageRuleMarkdown () + "\n\n"

              if System.Environment.GetEnvironmentVariable "FUARAN_REGEN_ERROR_CODES" = "1" then
                  System.IO.File.WriteAllText(path, text.Substring(0, first) + expected + text.Substring last)
              else
                  Expect.equal
                      (text.Substring(first, last - first))
                      expected
                      "regenerate with FUARAN_REGEN_ERROR_CODES=1"
          } ]

[<Tests>]
let phase3179ApplyTests =
    testList
        "Phase 3179 — Box.ThemeScope and Embed.SrcDoc apply semantics (D80)"
        [ test "UpdateProp writes valid ThemeScope, refuses bad key/CSS value, and null clears to None" {
              let tree: Node<Msg> = Fuaran.section "b1" [ Fuaran.markdown "m1" "hi" ]

              let setOp =
                  wireUpdateProp
                      """{"$type":"UpdateProp","target":"b1","path":"ThemeScope","value":{"--fuaran-color-primary":"#0f766e"}}"""

              let updated =
                  match Apply.apply setOp tree with
                  | Ok t -> t
                  | Error e -> failtestf "UpdateProp ThemeScope failed: %A" e

              match updated.Kind with
              | NodeKind.Box spec ->
                  Expect.equal
                      spec.ThemeScope
                      (Some(Map.ofList [ "--fuaran-color-primary", "#0f766e" ]))
                      "ThemeScope set"
              | other -> failtestf "expected Box, got %A" other

              let badKeyOp =
                  wireUpdateProp """{"$type":"UpdateProp","target":"b1","path":"ThemeScope","value":{"color":"#111"}}"""

              match Apply.apply badKeyOp tree with
              | Error _ -> ()
              | Ok _ -> failtest "invalid key in UpdateProp ThemeScope must fail"

              let badCssOp =
                  wireUpdateProp
                      """{"$type":"UpdateProp","target":"b1","path":"ThemeScope","value":{"--fuaran-color-primary":"url(https://x)"}}"""

              match Apply.apply badCssOp tree with
              | Error _ -> ()
              | Ok _ -> failtest "unsafe CSS value in UpdateProp ThemeScope must fail"

              let clearOp =
                  TreeOp.UpdateProp(NodeId "b1", "ThemeScope", PropValue.Native(nn (Option<Map<string, string>>.None)))

              let cleared =
                  match Apply.apply clearOp updated with
                  | Ok t -> t
                  | Error e -> failtestf "clearing ThemeScope failed: %A" e

              match cleared.Kind with
              | NodeKind.Box spec -> Expect.equal spec.ThemeScope None "None clears ThemeScope back to None"
              | other -> failtestf "expected Box, got %A" other
          }

          test
              "UpdateProp SrcDoc clears Src, refuses clearing SrcDoc when Src is None, and ReplaceBinding Src clears SrcDoc" {
              let urlEmbed: Node<Msg> =
                  Fuaran.section "root" [ Fuaran.embed "e1" "https://player.example/v/1" "Player" ]

              let toInline =
                  wireUpdateProp """{"$type":"UpdateProp","target":"e1","path":"SrcDoc","value":"<p>inline</p>"}"""

              let inlined =
                  match Apply.apply toInline urlEmbed with
                  | Ok t -> t
                  | Error e -> failtestf "switching Embed to SrcDoc failed: %A" e

              match inlined.Kind with
              | NodeKind.Box boxSpec ->
                  match boxSpec.Children[0].Kind with
                  | NodeKind.Embed spec ->
                      Expect.isTrue spec.Src.IsNone "UpdateProp SrcDoc clears Src"
                      Expect.equal spec.SrcDoc (Some "<p>inline</p>") "UpdateProp SrcDoc sets SrcDoc"
                  | other -> failtestf "expected Embed, got %A" other
              | other -> failtestf "expected Box, got %A" other

              let clearSrcDocOp =
                  TreeOp.UpdateProp(NodeId "e1", "SrcDoc", PropValue.Native(nn (Option<string>.None)))

              match Apply.apply clearSrcDocOp inlined with
              | Error _ -> ()
              | Ok _ -> failtest "clearing SrcDoc while Src is None must fail XOR check"

              let replaceSrcOp: TreeOp<Msg> =
                  TreeOp.ReplaceBinding(NodeId "e1", "Src", Binding.Static(Some(nn "https://player.example/v/2")))

              let backToUrl =
                  match Apply.apply replaceSrcOp inlined with
                  | Ok t -> t
                  | Error e -> failtestf "ReplaceBinding Src failed: %A" e

              match backToUrl.Kind with
              | NodeKind.Box boxSpec ->
                  match boxSpec.Children[0].Kind with
                  | NodeKind.Embed spec ->
                      Expect.isTrue spec.Src.IsSome "ReplaceBinding sets Src"
                      Expect.equal spec.SrcDoc None "ReplaceBinding Src clears SrcDoc"
                  | other -> failtestf "expected Embed, got %A" other
              | other -> failtestf "expected Box, got %A" other
          } ]

[<Tests>]
let phase3180ApplyTests =
    testList
        "Phase 3180 — Box.KeyBindings and ScrollArea.FollowEnd apply semantics (D81)"
        [ test "UpdateProp writes valid KeyBindings, refuses duplicate keys, and clears back to empty" {
              let tree: Node<Msg> = Fuaran.section "b1" [ Fuaran.markdown "m1" "hi" ]

              let setOp =
                  wireUpdateProp
                      """{"$type":"UpdateProp","target":"b1","path":"KeyBindings","value":[{"action":{"$type":"Notify","channel":"go","payload":true},"key":"ArrowUp"},{"action":{"$type":"Print"},"key":"Escape"}]}"""

              let updated =
                  match Apply.apply setOp tree with
                  | Ok t -> t
                  | Error e -> failtestf "UpdateProp KeyBindings failed: %A" e

              match updated.Kind with
              | NodeKind.Box spec ->
                  Expect.equal (spec.KeyBindings |> List.map _.Key) [ BoxKey.ArrowUp; BoxKey.Escape ] "KeyBindings set"
              | other -> failtestf "expected Box, got %A" other

              let dupOp =
                  wireUpdateProp
                      """{"$type":"UpdateProp","target":"b1","path":"KeyBindings","value":[{"action":{"$type":"Print"},"key":"Enter"},{"action":{"$type":"Print"},"key":"Enter"}]}"""

              match Apply.apply dupOp tree with
              | Error _ -> ()
              | Ok _ -> failtest "duplicate key in UpdateProp KeyBindings must fail"

              let clearOp =
                  wireUpdateProp """{"$type":"UpdateProp","target":"b1","path":"KeyBindings","value":[]}"""

              match Apply.apply clearOp updated with
              | Ok t ->
                  match t.Kind with
                  | NodeKind.Box spec -> Expect.isEmpty spec.KeyBindings "cleared KeyBindings back to empty"
                  | other -> failtestf "expected Box, got %A" other
              | Error e -> failtestf "clearing KeyBindings failed: %A" e
          }

          test "UpdateProp toggles ScrollArea.FollowEnd cleanly" {
              let sa: Node<Msg> =
                  Fuaran.scrollArea
                      "sa1"
                      { Defaults.scrollArea with
                          Children = [ Fuaran.markdown "m1" "line" ] }

              let setOp =
                  wireUpdateProp """{"$type":"UpdateProp","target":"sa1","path":"FollowEnd","value":true}"""

              match Apply.apply setOp sa with
              | Ok t ->
                  match t.Kind with
                  | NodeKind.ScrollArea spec -> Expect.isTrue spec.FollowEnd "FollowEnd toggled on"
                  | other -> failtestf "expected ScrollArea, got %A" other
              | Error e -> failtestf "UpdateProp FollowEnd failed: %A" e
          } ]
