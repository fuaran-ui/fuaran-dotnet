module Fuaran.UI.Program.Bounded.Tests.BoundedDriverTests

// ─── The no-`'Msg` bounded driver (server placement) ────────────────
//
// Drives an emitted, wire-decoded tree with NO hand-authored update / view.
// Fixture: a dashboard with a button (OnClick = SetState) + a Markdown whose
// text is `TextSource.Bound(Binding.State "msg")`. Clicking the button mutates
// the store; the bounded driver re-resolves the FIXED tree's bindings to
// Static, diffs, and patches only the changed node. Tests cover re-resolution,
// the binding-blind-diff fix, G1 rejection, G2 budgets, client effects, the
// op-stream sink, and dual-host determinism.

open Expecto
open Fuaran.ClientEffects
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops.Types
open Fuaran.UI.Ops.Introspect
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation
open Fuaran.Program.Bounded
open Fuaran.UI.Program
open Fuaran.UI.Program.BoundedDriver
open Fuaran.UI.Ops
open Fuaran.UI.OpStream.Abstractions
open Fuaran.UI.Renderer.BindingResolver

let private o (v: 'T) : obj = box v |> Unchecked.nonNull

/// Scalar → `JVal` for test payloads (same shape as BoundedActionsTests.jv).
let private jv (v: obj) : Fuaran.Core.JVal =
    match v with
    | :? int as i -> Fuaran.Core.JInt i
    | :? string as s -> Fuaran.Core.JStr s
    | :? bool as b -> Fuaran.Core.JBool b
    | :? float as f -> Fuaran.Core.JFloat f
    | other -> failwith (sprintf "jv: unsupported test payload %A" other)

/// A Markdown node whose text is bound to a `State` key (the reactive node).
let private boundMarkdown (id: string) (key: string) (dflt: string) : Node<obj> =
    let n = Fuaran.markdown id "placeholder"

    { n with
        Kind =
            NodeKind.Markdown(
                { Citations = []
                  Text = TextSource.Bound(Binding.State(key, Some dflt)) }
            ) }

/// A dashboard: a button (OnClick supplied) + the reactive Markdown bound to
/// state key "msg" (default "init").
// Bounded sessions consume a `WireTree`; these authored test trees stand in for
// decoded ones (their closures are equally inert to the bounded driver, which
// never invokes them — the SAFETY tests below pin exactly that). `mkTreeNode`
// exposes the raw authored `Node<obj>` for the encode / resolveTree sites.
let private mkTreeNode (onClick: Action<obj>) : Node<obj> =
    Fuaran.dashboard
        "root"
        { Defaults.dashboard<obj> with
            Children =
                [ Fuaran.button
                      "set"
                      { Defaults.button<obj> with
                          OnClick = Some(onClick) }
                  boundMarkdown "count" "msg" "init" ] }

let private mkTree (onClick: Action<obj>) : WireTree = WireTree.ofDecoded (mkTreeNode onClick)

let private stubRender (n: Node<obj>) : string =
    let s = n.Id
    $"<f id='{s}'/>"

let private clickEv (nodeId: string) : LiveEvent =
    { ConnId = "c1"
      NodeId = nodeId
      Event = "click"
      Payload = Map.empty
      LastSeq = 0 }

/// The resolved Markdown text at `id`, as the resolved `Literal` string (the
/// dual-host-parity probe). `None` if absent or still a non-Literal TextSource
/// (TextSource carries closures so it has no equality — compare the string).
let private markdownLiteral (tree: Node<obj>) (id: string) : string option =
    match findNode (NodeId id) tree with
    | Some node ->
        match node.Kind with
        | NodeKind.Markdown({ Text = TextSource.Literal s }) -> Some s
        | _ -> None
    | None -> None

let private isReplaceOf (id: string) (p: DomPatch) : bool =
    match p with
    | DomPatch.ReplaceFragment(i, _) -> i = id
    | _ -> false

[<Tests>]
let tests =
    testList
        "Phase 153 — bounded driver"
        [ test "init re-resolves a State-bound TextSource to its default Literal" {
              let session =
                  BoundedDriver.init
                      (BoundedServices.createPermissive stubRender)
                      empty
                      (mkTree (Action.SetState("msg", Some(jv "x"), None)))

              Expect.equal (markdownLiteral session.Resolved "count") (Some "init") "default resolved"
          }

          test "a SetState click re-resolves the bound node and patches only it" {
              let session =
                  BoundedDriver.init
                      (BoundedServices.createPermissive stubRender)
                      empty
                      (mkTree (Action.SetState("msg", Some(jv "updated"), None)))

              let session2, out = BoundedDriver.step session (clickEv "set")

              Expect.isNone out.Rejected "not rejected"
              Expect.equal session2.Store.State (Map.ofList [ "msg", o "updated" ]) "store wrote msg=updated"
              Expect.equal (markdownLiteral session2.Resolved "count") (Some "updated") "bound node re-resolved"

              Expect.isTrue (out.Patches |> List.exists (isReplaceOf "count")) "the bound Markdown was patched"
              Expect.isFalse (out.Patches |> List.exists (isReplaceOf "set")) "the unrelated button was NOT patched"
          }

          test "binding-blind-diff fix: a SetState that does not change the resolved value yields no patch" {
              // Default is already "init"; setting "msg" -> "init" leaves the
              // resolved tree identical, so the diff is empty (the resolve-to-
              // Static pass is what lets the diff see *real* value changes).
              let session =
                  BoundedDriver.init
                      (BoundedServices.createPermissive stubRender)
                      empty
                      (mkTree (Action.SetState("msg", Some(jv "init"), None)))

              let _, out = BoundedDriver.step session (clickEv "set")
              Expect.isNone out.Rejected "not rejected"
              Expect.isEmpty out.Patches "no patch when the resolved value is unchanged"
          }

          test "Navigate click → ClientEffect, store + tree unchanged" {
              let session =
                  BoundedDriver.init
                      (BoundedServices.createPermissive stubRender)
                      empty
                      (mkTree (Action.Navigate(TextSource.Literal "/next", NavigateTarget.Self)))

              let session2, out = BoundedDriver.step session (clickEv "set")

              Expect.equal
                  out.Effects
                  [ ClientEffect.Navigate("/next", Fuaran.ClientEffects.NavigateTarget.Self) ]
                  "navigate effect shipped"

              Expect.isEmpty out.Patches "no DOM patch for a pure client effect"
              Expect.equal session2.Store.State empty.State "store unchanged"
          }

          test "G1: an unknown node id is rejected; store unchanged, no patch" {
              let session =
                  BoundedDriver.init
                      (BoundedServices.createPermissive stubRender)
                      empty
                      (mkTree (Action.SetState("msg", Some(jv "x"), None)))

              let session2, out = BoundedDriver.step session (clickEv "ghost")

              match out.Rejected with
              | Some(Gate(RejectReason.UnknownNode "ghost")) -> ()
              | other -> failtestf "expected Gate(UnknownNode 'ghost'), got %A" other

              Expect.isEmpty out.Patches "no patch on G1 reject"
              Expect.equal session2.Store.State empty.State "store unchanged on reject"
          }

          test "G2: a bounded-action cascade over MaxActions is rejected (no hang, no mutation)" {
              // A pathological 200-action Chain against the default budget (64).
              let bigChain =
                  Action.Chain [ for i in 1..200 -> Action.SetState(sprintf "k%d" i, Some(jv i), None) ]

              let session =
                  BoundedDriver.init (BoundedServices.createPermissive stubRender) empty (mkTree bigChain)

              let session2, out = BoundedDriver.step session (clickEv "set")

              match out.Rejected with
              | Some(BudgetExceeded _) -> ()
              | other -> failtestf "expected BudgetExceeded, got %A" other

              Expect.isEmpty out.Patches "no patch on budget breach"
              Expect.equal session2.Store.State empty.State "store unchanged on budget breach"
          }

          test "G2: a tree larger than MaxNodes is rejected" {
              let services =
                  { BoundedServices.createPermissive stubRender with
                      Budget =
                          { InteractionBudget.defaults with
                              MaxNodes = 1 } }

              // The fixture tree has 3 nodes (dashboard + button + markdown) > 1.
              let session =
                  BoundedDriver.init services empty (mkTree (Action.SetState("msg", Some(jv "x"), None)))

              let _, out = BoundedDriver.step session (clickEv "set")

              match out.Rejected with
              | Some(BudgetExceeded _) -> ()
              | other -> failtestf "expected BudgetExceeded (MaxNodes), got %A" other
          }

          // ── Phase 790: the budget is COST-aware, not node-count-blind ───────
          //
          // A Chart is ONE node, so a node count prices a chart carrying ten
          // thousand points the same as an empty one — the shape that let a
          // bounded-looking tree carry unbounded render work. The budget now
          // weights a data-bearing node by the data it carries.

          test "G2 (Phase 790): a data-bearing node is priced by its payload, not as one node" {
              let rows: Map<string, obj> seq =
                  Seq.ofList [ for i in 1..200 -> Map.ofList [ "x", o (sprintf "c%d" i); "y", o (float i) ] ]

              let chart: Node<obj> =
                  { Fuaran.markdown "chart" "placeholder" with
                      Kind =
                          NodeKind.Chart(
                              // Every member this test does not name is the
                              // documented default, Annotations included: the
                              // test prices a chart by the 200 rows it carries,
                              // and an annotation would be a second thing weighed.
                              { Defaults.chart<obj> with
                                  Kind = ChartKind.Bar
                                  Source = Binding.Static(Some rows)
                                  XField = "x"
                                  YFields = [ "y" ] }
                          ) }

              let tree =
                  WireTree.ofDecoded (
                      Fuaran.dashboard
                          "root"
                          { Defaults.dashboard<obj> with
                              Children =
                                  [ Fuaran.button
                                        "set"
                                        { Defaults.button<obj> with
                                            OnClick = Some(Action.SetState("msg", Some(jv "x"), None)) }
                                    chart ] }
                  )

              // Three NODES, but 200 points of render cost. A budget of 50 is
              // far above the node count and far below the cost.
              let services =
                  { BoundedServices.createPermissive stubRender with
                      Budget =
                          { InteractionBudget.defaults with
                              MaxNodes = 50 } }

              let session = BoundedDriver.init services empty tree

              Expect.isGreaterThan
                  session.NodeCount
                  50
                  "the chart's payload is priced into the tree cost (a bare node count would be 3)"

              let _, out = BoundedDriver.step session (clickEv "set")

              match out.Rejected with
              | Some(BudgetExceeded _) -> ()
              | other -> failtestf "expected BudgetExceeded on render cost, got %A" other
          }

          test "G2 (Phase 790): a data-free tree still costs exactly its node count" {
              let session =
                  BoundedDriver.init
                      (BoundedServices.createPermissive stubRender)
                      empty
                      (mkTree (Action.SetState("msg", Some(jv "x"), None)))

              Expect.equal session.NodeCount 3 "dashboard + button + markdown — unchanged from the pre-790 count"
          }

          test "FGP 5: applied ops are emitted to the OnApply sink" {
              let captured = ResizeArray<TreeOp<obj> list>()

              let services =
                  { BoundedServices.createPermissive stubRender with
                      OnApply = captured.Add }

              let session =
                  BoundedDriver.init services empty (mkTree (Action.SetState("msg", Some(jv "updated"), None)))

              let _, _ = BoundedDriver.step session (clickEv "set")
              Expect.equal captured.Count 1 "OnApply fired once"
              Expect.isNonEmpty (List.head (List.ofSeq captured)) "the applied op list is non-empty"
          }

          test "dual-host parity: resolveTree is deterministic and matches direct resolution" {
              let store =
                  { empty with
                      State = Map.ofList [ "msg", o "deterministic" ] }

              let tree = mkTreeNode (Action.SetState("msg", Some(jv "x"), None))
              let r1 = Resolve.resolveTree store tree
              let r2 = Resolve.resolveTree store tree
              Expect.equal (markdownLiteral r1 "count") (markdownLiteral r2 "count") "resolveTree is deterministic"
              Expect.equal (markdownLiteral r1 "count") (Some "deterministic") "matches the store value"
          }

          test "a scalar Transform in a Metric's value and text slots resolves through the scalar path" {
              let rows =
                  match
                      Fuaran.Core.ColumnCodec.decode
                          """{"columns":{"v":{"validity":[true,true,true],"values":[1,2,3]}},"schema":[{"name":"v","type":"int"}]}"""
                  with
                  | Ok(Fuaran.Core.Embedded t) -> t
                  | other -> failtestf "fixture table did not decode: %A" other

              let total () : Binding<'T> =
                  Binding.Transform(
                      TransformSource.Data(Fuaran.Core.Embedded rows),
                      [ Fuaran.Compute.GroupBy(
                            [],
                            [ { Name = "total"
                                Fn = Fuaran.Core.Sum
                                Of = "v"
                                Weight = None } ]
                        ) ],
                      None
                  )

              let metric =
                  Fuaran.metric
                      "total"
                      { Defaults.metric with
                          Label = TextSource.Bound(total ())
                          Value = total () }

              match (UiWitness.resolveOwnFields BindingSources.empty metric).Kind with
              | NodeKind.Metric s ->
                  match s.Value with
                  | Binding.Static(Some v) -> Expect.equal v 6.0 "the value is the pipeline's one cell"
                  | other -> failtestf "the value slot was left unresolved: %A" other

                  match s.Label with
                  | TextSource.Literal t -> Expect.equal t "6" "the text slot is the pipeline's one cell"
                  | other -> failtestf "the text slot was left unresolved: %A" other
              | other -> failtestf "not a metric: %A" other
          }

          // ── A writable control's binding survives re-resolution ───────────
          // The reference renderer writes a control's change back ONLY to a
          // State / Filter binding on the control. Re-resolution used to swap
          // that binding for its literal value, so after one pass a pick had
          // nowhere to go.
          test "a State-bound Select keeps a writable binding through re-resolution, carrying the resolved value" {
              let node =
                  Fuaran.select
                      "pick"
                      { Defaults.select with
                          Value = Some(Binding.State("choice", Some "a")) }

              let storeWith v =
                  { BindingSources.empty with
                      State = Map.ofList [ "choice", o v ] }

              let resolved = UiWitness.resolveOwnFields (storeWith "b") node

              match resolved.Kind with
              | NodeKind.Select s ->
                  match s.Value with
                  | Some(Binding.State("choice", Some shown) as b) ->
                      Expect.equal shown "b" "the resolved value is carried for display"
                      Expect.isTrue (Fuaran.UI.BindingWalk.isWriteBackTarget b) "the pick still has somewhere to go"
                  | other -> failtestf "the Select's value binding was not kept writable: %A" other

                  // A pick writes the store; the next re-resolution of the same
                  // base tree reads it.
                  match (UiWitness.resolveOwnFields (storeWith "c") node).Kind with
                  | NodeKind.Select s2 ->
                      match s2.Value with
                      | Some(Binding.State("choice", Some shown)) -> Expect.equal shown "c" "the pick is shown"
                      | other -> failtestf "after the pick: %A" other
                  | other -> failtestf "not a select: %A" other
              | other -> failtestf "not a select: %A" other
          }

          test "a Filter-bound Select, a Tabs and a Disclosure keep their writable bindings through re-resolution" {
              let sources =
                  { BindingSources.empty with
                      State = Map.ofList [ "tab", o 1; "open", o true ] }

              let writable (what: string) (b: Binding<'T>) =
                  Expect.isTrue (Fuaran.UI.BindingWalk.isWriteBackTarget b) (what + " is still a write-back target")

              match
                  (UiWitness.resolveOwnFields
                      sources
                      (Fuaran.tabs
                          "t"
                          { Defaults.tabs with
                              ActiveIndex = Binding.State("tab", Some 0) }))
                      .Kind
              with
              | NodeKind.Tabs s ->
                  writable "Tabs.ActiveIndex" s.ActiveIndex

                  match s.ActiveIndex with
                  | Binding.State(_, Some shown) -> Expect.equal shown 1 "the resolved index is carried"
                  | other -> failtestf "tabs: %A" other
              | other -> failtestf "not tabs: %A" other

              match
                  (UiWitness.resolveOwnFields
                      sources
                      (Fuaran.disclosure
                          "d"
                          { Defaults.disclosure with
                              Open = Binding.State("open", Some false) }))
                      .Kind
              with
              | NodeKind.Disclosure s -> writable "Disclosure.Open" s.Open
              | other -> failtestf "not a disclosure: %A" other

              match
                  (UiWitness.resolveOwnFields
                      sources
                      (Fuaran.select
                          "f"
                          { Defaults.select with
                              Value = Some(Binding.Filter("region", Some "n")) }))
                      .Kind
              with
              | NodeKind.Select s -> writable "Select.Value (Filter)" s.Value.Value
              | other -> failtestf "not a select: %A" other
          }

          test "a State-bound Switch selector carries the store's value through re-resolution" {
              let sources =
                  { BindingSources.empty with
                      State = Map.ofList [ "mode", o "bold" ] }

              let node =
                  Fuaran.``switch``
                      "sw"
                      { Defaults.``switch`` with
                          On = Binding.State("mode", Some "plain") }

              // The renderer reads a Switch's selector from its own state store
              // and falls back to the binding's default; the program's store is
              // a different one, so the default must carry the value the
              // program holds, or a bounded write never reaches the branch.
              match (UiWitness.resolveOwnFields sources node).Kind with
              | NodeKind.Switch s ->
                  Expect.equal
                      (match s.On with
                       | Binding.State(k, d) -> Some(k, d)
                       | _ -> None)
                      (Some("mode", Some "bold"))
                      "the selector stays a State binding, its default carrying the store's value"
              | other -> failtestf "not a switch: %A" other
          }

          test "a declarative State-bound Select pick updates the store and re-resolves a Transform Metric" {
              let table =
                  match
                      Fuaran.Core.ColumnCodec.decode
                          """{"columns":{"region":{"validity":[true,true,true],"values":["North","South","West"]},"revenue":{"validity":[true,true,true],"values":[54050.0,57550.0,65200.0]}},"schema":[{"name":"region","type":"string"},{"name":"revenue","type":"float"}]}"""
                  with
                  | Ok(Fuaran.Core.Embedded t) -> t
                  | other -> failtestf "fixture table did not decode: %A" other

              let regionScope =
                  Fuaran.Compute.Binary(
                      Fuaran.Compute.Or,
                      Fuaran.Compute.Binary(
                          Fuaran.Compute.Eq,
                          Fuaran.Compute.ColExpr.Param "region",
                          Fuaran.Compute.ColExpr.Lit(Fuaran.Core.Str "All")
                      ),
                      Fuaran.Compute.Binary(
                          Fuaran.Compute.Eq,
                          Fuaran.Compute.Col "region",
                          Fuaran.Compute.ColExpr.Param "region"
                      )
                  )

              let regionParam: TransformParam =
                  { From = Binding.State("explorer.region", Some(Fuaran.Core.JStr "All"))
                    Name = "region"
                    Field = None }

              let totalRevenue =
                  [ Fuaran.Compute.Filter regionScope
                    Fuaran.Compute.GroupBy(
                        [],
                        [ { Name = "revenue"
                            Fn = Fuaran.Core.Sum
                            Of = "revenue"
                            Weight = None } ]
                    ) ]

              let opt v : SelectOption =
                  { Label = TextSource.Literal v
                    Value = v }

              let tree =
                  Fuaran.dashboard
                      "ex-explorer"
                      { Defaults.dashboard<obj> with
                          Children =
                              [ Fuaran.select
                                    "ex-explorer-region"
                                    { Defaults.select<obj> with
                                        Label = TextSource.Literal "Region"
                                        Source =
                                            Binding.Static(Some [ opt "All"; opt "North"; opt "South"; opt "West" ])
                                        Value = Some(Binding.State("explorer.region", Some "All")) }
                                Fuaran.metric
                                    "ex-explorer-total"
                                    { Defaults.metric with
                                        Label = TextSource.Literal "Revenue in view"
                                        Value =
                                            Binding.Transform(
                                                TransformSource.Data(Fuaran.Core.Embedded table),
                                                totalRevenue,
                                                Some [ regionParam ]
                                            ) } ] }

              let metricValue (t: Node<obj>) =
                  match findNode (NodeId "ex-explorer-total") t with
                  | Some { Kind = NodeKind.Metric m } ->
                      match m.Value with
                      | Binding.Static(Some v) -> Some v
                      | _ -> None
                  | _ -> None

              let session0 =
                  BoundedDriver.init (BoundedServices.createPermissive stubRender) empty (WireTree.ofDecoded tree)

              Expect.equal (metricValue session0.Resolved) (Some 176800.0) "initial all-regions revenue"

              let changeEv: LiveEvent =
                  { ConnId = "c1"
                    NodeId = "ex-explorer-region"
                    Event = "change"
                    Payload = Map.ofList [ "value", LiveValue.Str "North" ]
                    LastSeq = 0 }

              let session1, out = BoundedDriver.step session0 changeEv
              Expect.isNone out.Rejected "declarative Select change is admitted"
              Expect.equal (Map.tryFind "explorer.region" session1.Store.State) (Some(o "North")) "store updated"
              Expect.equal (metricValue session1.Resolved) (Some 54050.0) "metric re-resolved to North total"
              Expect.isTrue (out.Patches |> List.exists (isReplaceOf "ex-explorer-total")) "metric patched"

              match findNode (NodeId "ex-explorer-region") session1.Resolved with
              | Some { Kind = NodeKind.Select s } ->
                  match s.Value with
                  | Some(Binding.State("explorer.region", Some "North")) -> ()
                  | other -> failtestf "expected writable State(explorer.region, Some North), got %A" other
              | other -> failtestf "expected Select node, got %A" other
          }

          // ── End-to-end: real wire JSON → decode → bounded driver ──────────
          test "end-to-end: a decoded wire tree drives a SetState click" {
              let authored = mkTreeNode (Action.SetState("msg", Some(jv "wire"), None))
              let json = CanonicalJson.encodeNode authored

              match JsonDecode.decodeNode json with
              | Error e -> failtestf "decode failed: %A" e
              | Ok decoded ->
                  let session =
                      BoundedDriver.init (BoundedServices.createPermissive stubRender) empty decoded

                  let session2, out = BoundedDriver.step session (clickEv "set")
                  Expect.isNone out.Rejected "not rejected"
                  Expect.equal (Map.tryFind "msg" session2.Store.State) (Some(o "wire")) "wire-decoded SetState applied"
                  Expect.isTrue (out.Patches |> List.exists (isReplaceOf "count")) "bound node patched from wire input"
          }

          test "SAFETY end-to-end: an authored closure cannot cross the wire and never executes" {
              let mutable invoked = false

              let throwing (_: obj) : obj =
                  invoked <- true
                  o "boom"

              // Author a Call with a real (side-effecting) onResult, then send it
              // over the wire: the canonical encoder erases the closure to the
              // "<closure>" sentinel, the decoder reads back an inert placeholder,
              // and the bounded driver no-ops the Call — the authored closure is
              // unreachable end-to-end (decode → drive), the invariant Phase 154
              // multi-tenant hosting rests on.
              let authored = mkTreeNode (Action.Call("https://x", Some throwing, None))

              let json = CanonicalJson.encodeNode authored

              match JsonDecode.decodeNode json with
              | Error e -> failtestf "decode failed: %A" e
              | Ok decoded ->
                  let session =
                      BoundedDriver.init (BoundedServices.createPermissive stubRender) empty decoded

                  let _, out = BoundedDriver.step session (clickEv "set")
                  Expect.isFalse invoked "the authored closure was erased at the wire boundary and never ran"
                  Expect.isNone out.Rejected "the decoded inert Call drives without error"

                  // Phase 212 — the no-op is observable, not a silent dead end:
                  // the step output carries a readable diagnostic naming the
                  // inert Call.
                  match out.Diagnostics with
                  | [ BoundedDiagnostic.UnsupportedOnBoundedPath(nodeId, action) ] ->
                      Expect.equal nodeId "set" "diagnostic names the originating node"
                      Expect.stringContains action "Call" "diagnostic names the inert action"
                  | other -> failtestf "expected one UnsupportedOnBoundedPath diagnostic, got %A" other
          }

          // ── Phase 781: the budget is charged BEFORE the walk it bounds ──────
          //
          // `init` used to price the whole tree and then resolve the whole tree,
          // with nothing comparing the cost against `MaxNodes` until the first
          // `step`. So the construction whose purpose is to refuse an oversized
          // tree walked it twice, in full, and only then declared it too
          // expensive. The cost walk is now iterative (it cannot overflow) and
          // stops the moment it passes the budget, and `resolveTree` is skipped
          // entirely for a tree that is already over.

          test "G2 ordering: the cost walk STOPS at the budget instead of pricing the whole tree" {
              // A wide tree whose true cost is far above the budget. If the walk
              // ran to completion the reported cost would be the full node count;
              // stopping early, it can only be a little past the ceiling.
              let children = [ for i in 1..400 -> Fuaran.markdown (sprintf "m%d" i) "x" ]

              let tree =
                  WireTree.ofDecoded (
                      Fuaran.dashboard
                          "root"
                          { Defaults.dashboard<obj> with
                              Children = children }
                  )

              let services =
                  { BoundedServices.createPermissive stubRender with
                      Budget =
                          { InteractionBudget.defaults with
                              MaxNodes = 5 } }

              let session = BoundedDriver.init services empty tree

              Expect.isGreaterThan session.NodeCount 5 "the tree is genuinely over budget"

              // The full cost is 401. Anything near that means the walk did not
              // stop — which is the defect, restated as a number.
              Expect.isLessThan
                  session.NodeCount
                  50
                  (sprintf
                      "the cost walk should stop just past MaxNodes = 5, not price all 401 nodes (got %d)"
                      session.NodeCount)
          }

          test "G2 ordering: an over-budget tree is still refused at step, unchanged" {
              // The observable contract must not have moved: `init` stays total,
              // and the refusal still arrives from `step`. The button is needed
              // because G1 (does this node exist and accept this event?) runs
              // ahead of G2 — an event naming an absent node is refused as
              // `UnknownNode` and never reaches the budget at all.
              let children =
                  Fuaran.button
                      "set"
                      { Defaults.button<obj> with
                          OnClick = Some(Action.SetState("msg", Some(jv "x"), None)) }
                  :: [ for i in 1..400 -> Fuaran.markdown (sprintf "m%d" i) "x" ]

              let tree =
                  WireTree.ofDecoded (
                      Fuaran.dashboard
                          "root"
                          { Defaults.dashboard<obj> with
                              Children = children }
                  )

              let services =
                  { BoundedServices.createPermissive stubRender with
                      Budget =
                          { InteractionBudget.defaults with
                              MaxNodes = 5 } }

              let session = BoundedDriver.init services empty tree
              let _, out = BoundedDriver.step session (clickEv "set")

              match out.Rejected with
              | Some(BudgetExceeded _) -> ()
              | other -> failtestf "expected BudgetExceeded, got %A" other
          }

          test "G2 ordering: a within-budget tree is priced exactly and still resolves" {
              // The other half — early exit must not corrupt the ordinary case.
              let session =
                  BoundedDriver.init
                      (BoundedServices.createPermissive stubRender)
                      empty
                      (mkTree (Action.SetState("msg", Some(jv "x"), None)))

              Expect.equal session.NodeCount 3 "dashboard + button + markdown, priced exactly"

              let _, out = BoundedDriver.step session (clickEv "set")
              Expect.isNone out.Rejected "a within-budget tree drives normally"
              Expect.isNonEmpty out.Patches "and still produces patches, so resolveTree ran"
          } ]

// ============================================================================
//  Phase 2822 — the bounded driver's step on the live board, measured before a
//  cone restriction is built.
//
//  Phase 1762 measured the hand-authored `Driver` step and named the bounded
//  driver as the place a cone-restricted re-resolve could be sound: there the
//  tree is fixed and bound, every step re-resolves the whole base tree against
//  the new store, and the update IS the state write. This is that port: 1762's
//  24-site board over one shared orders table, held BOUND as the bounded driver
//  holds a decoded tree, stepped by the bounded driver's own stages.
//
//  `measureStepCost` is the timing harness behind
//  `docs/SERVER-DRIVEN-STEP-COST.md` ("The bounded driver"). It runs only when
//  `FUARAN_STEP_COST` is set. The structural legs below run on every gate and
//  pin the facts the decision stands on.
// ============================================================================

/// 1762's board, bound: each site's target is a one-key `State` read and its
/// league table a live `Transform` over the shared `$state.orders`.
module private LiveBoard =
    open Fuaran.Core
    open Fuaran.Compute
    open Fuaran.UI.Renderer

    let sites = 24
    let topN = 10
    let ordersKey = "orders"
    let targetKey (site: int) = sprintf "target-%02d" site
    let valueOf (row: int) = float ((row * 7919) % 10000) / 10.0

    let ordersTable (rows: int) (edits: Map<int, float>) : Table =
        { Schema =
            [ Field.create "id" IntType
              Field.create "site" IntType
              Field.create "value" FloatType ]
          Columns =
            [ Column.ofInts "id" (Vector.init rows id) AllValid
              Column.ofInts "site" (Vector.init rows (fun i -> i % sites)) AllValid
              Column.ofFloats
                  "value"
                  (Vector.init rows (fun i -> Map.tryFind i edits |> Option.defaultWith (fun () -> valueOf i)))
                  AllValid ] }

    /// One site's league table: its own orders, highest value first, top ten.
    let siteBinding (site: int) : Binding<Row seq> =
        Binding.Transform(
            TransformSource.Live(Binding.State(ordersKey, None), Embedded { Schema = []; Columns = [] }),
            [ Filter(Binary(Eq, Col "site", Lit(Int site)))
              Sort [ Slot.Lit "value", Desc ]
              Limit(Slot.Lit topN, Slot.Lit 0) ],
            None
        )

    let private metricNode (id: string) (value: Binding<float>) : Node<obj> =
        let node = Fuaran.markdown id ""

        { node with
            Kind =
                NodeKind.Metric
                    { Defaults.metric with
                        Label = TextSource.Literal "Target"
                        Value = value } }

    let private gridNode (id: string) (source: Binding<Row seq>) : Node<obj> =
        let node = Fuaran.table id Defaults.table

        match node.Kind with
        | NodeKind.DataGrid grid ->
            { node with
                Kind =
                    NodeKind.DataGrid
                        { grid with
                            Source = source
                            StaticRows = None
                            Columns = [ TableColumn.text "id"; TableColumn.text "value" ] } }
        | _ -> node

    /// The one-key write, as the bounded driver takes it: a click whose action
    /// writes site 3's target.
    let setTarget: Action<obj> = Action.SetState(targetKey 3, Some(JFloat 250.0), None)

    /// The board as a decoded tree: the write's button, then one card per site
    /// holding its title, its target and its league table.
    let tree: Node<obj> =
        Fuaran.dashboard
            "board"
            { Defaults.dashboard<obj> with
                Children =
                    [ yield
                          Fuaran.button
                              "set-target"
                              { Defaults.button<obj> with
                                  OnClick = Some(setTarget) }
                      for site in 0 .. sites - 1 do
                          yield
                              Fuaran.card
                                  (sprintf "site-%02d" site)
                                  { Defaults.card with
                                      Children =
                                          [ Fuaran.markdown (sprintf "site-%02d-title" site) (sprintf "Site %02d" site)
                                            metricNode
                                                (sprintf "site-%02d-target" site)
                                                (Binding.State(targetKey site, None))
                                            gridNode (sprintf "site-%02d-top" site) (siteBinding site) ] } ] }

    let private nonNull (x: 'a) : obj = Unchecked.nonNull (box x)

    /// The store the board starts from: the orders table as a prepared version
    /// and every site's target.
    let store (rows: int) : BindingSources =
        { BindingSources.empty with
            State =
                Map.ofList
                    [ yield ordersKey, nonNull (DataFrame.prepare (ordersTable rows Map.empty))
                      for site in 0 .. sites - 1 do
                          yield targetKey site, nonNull 100.0 ] }

    /// Site 5's best order, the row the shared-table write raises.
    let editedRow (rows: int) : int =
        [ 5..sites .. rows - 1 ] |> List.maxBy valueOf

    /// The shared-table write: a new orders table with site 5's best order
    /// raised, handed to the store whole, as a host writes a table.
    let orderWrite (rows: int) (s: BindingSources) : BindingSources =
        let row = editedRow rows

        { s with
            State =
                Map.add
                    ordersKey
                    (nonNull (DataFrame.prepare (ordersTable rows (Map.ofList [ row, valueOf row + 0.5 ]))))
                    s.State }

    /// The one-key write's store, as the interpreter leaves it.
    let targetWrite (s: BindingSources) : BindingSources =
        { s with
            State = Map.add (targetKey 3) (nonNull 250.0) s.State }

    /// The tables a write moves, as a host handed them: before and after.
    let tablesOf (s: BindingSources) : Table =
        match Map.tryFind ordersKey s.State with
        | Some(:? Prepared as p) -> DataFrame.toTable p
        | _ -> failwith "the board's store holds no prepared orders table"

    /// What resolving every league table costs, as a bounded step would pay it
    /// if its re-resolution covered a `DataGrid`.
    let resolveTables (s: BindingSources) (only: int seq) : Row list list =
        [ for site in only ->
              match BindingResolver.resolve<Row seq> s (siteBinding site) with
              | BindingResolver.Resolved rows -> List.ofSeq rows
              | other -> failwithf "site %d did not resolve: %A" site other ]

    /// The ordinal row delta between two tables (the board's rows never move).
    let delta (before: Table) (after: Table) : TableDelta = Delta.diffByOrdinal before after

    /// The row-aware cone of a delta: the sites whose rows it touched, read off
    /// each touched row's `site` cell at both ends. A delta that cannot name
    /// its rows (`FullRefresh`) touches every site — the conservative verdict.
    let rowAwareSites (before: Table) (after: Table) (d: TableDelta) : Set<int> =
        match d with
        | FullRefresh -> Set.ofList [ 0 .. sites - 1 ]
        | RowSet rs ->
            let siteAt (t: Table) (i: int) =
                match Table.tryColumn "site" t with
                | Some c when i < Table.rowCount t ->
                    match Column.cell i c with
                    | Cell.Int s -> Some(int s)
                    | _ -> None
                | _ -> None

            rs.Rows
            |> List.collect (fun (r, _) ->
                match r with
                | ByOrdinal i -> [ siteAt before i; siteAt after i ]
                | ByKey _ -> [ None ])
            |> List.fold
                (fun acc s ->
                    match acc, s with
                    | None, _
                    | _, None -> None
                    | Some set, Some site -> Some(Set.add site set))
                (Some Set.empty)
            |> Option.defaultValue (Set.ofList [ 0 .. sites - 1 ])

/// The counterfactual restricted step (Phase 2822): re-resolve only the readers
/// in a write's binding cone and diff only the subtrees holding one. Measured
/// here, against the whole step, before anything is built.
module private ConeStep =
    open Fuaran.UI.Renderer

    /// The parent of every node of a base tree, by id — built once per tree.
    let parents (root: Node<obj>) : Map<string, string> =
        let rec go (acc: Map<string, string>) (n: Node<obj>) =
            UiWitness.nodes.Children n
            |> List.fold (fun acc c -> go (Map.add c.Id n.Id acc) c) acc

        go Map.empty root

    /// The readers and every ancestor of one: the nodes a restricted walk enters.
    let hot (parents: Map<string, string>) (readers: Set<string>) : Set<string> =
        let rec up (acc: Set<string>) (id: string) =
            if Set.contains id acc then
                acc
            else
                let acc = Set.add id acc

                match Map.tryFind id parents with
                | Some p -> up acc p
                | None -> acc

        readers |> Set.fold up Set.empty

    /// The state keys a write changed, as the graph's inputs.
    let changed (before: BindingSources) (after: BindingSources) : BindingGraph.Input list =
        Set.union (before.State |> Map.keys |> Set.ofSeq) (after.State |> Map.keys |> Set.ofSeq)
        |> Seq.filter (fun k ->
            match Map.tryFind k before.State, Map.tryFind k after.State with
            | Some a, Some b -> not (obj.ReferenceEquals(a, b) || a.Equals b)
            | None, None -> false
            | _ -> true)
        |> Seq.map BindingGraph.Input.State
        |> List.ofSeq

    /// Re-resolve the cone's readers against `store` and keep every other node
    /// of the previous resolved tree. Returns the tree and the (before, after)
    /// pair of each outermost reader, in walk order.
    let resolve
        (store: BindingSources)
        (readers: Set<string>)
        (hot: Set<string>)
        (baseTree: Node<obj>)
        (prev: Node<obj>)
        : Node<obj> * (Node<obj> * Node<obj>) list =
        let pairs = ResizeArray()

        let rec go (inReader: bool) (b: Node<obj>) (p: Node<obj>) : Node<obj> =
            if not (Set.contains b.Id hot) then
                p
            else
                let isReader = Set.contains b.Id readers
                let own = if isReader then UiWitness.resolveOwnFields store b else p

                let n =
                    match UiWitness.nodes.Children b with
                    | [] -> own
                    | kids ->
                        UiWitness.nodes.ReplaceChildren
                            own
                            (List.map2 (go (inReader || isReader)) kids (UiWitness.nodes.Children p))

                if isReader && not inReader then
                    pairs.Add(p, n)

                n

        let tree = go false baseTree prev
        tree, List.ofSeq pairs

    /// The restricted step end to end: the write's cone over `graph`, its
    /// readers re-resolved, the outermost readers' subtrees diffed. Returns the
    /// resolved tree, the ops, the cone's readers and the re-resolved pairs.
    let step
        (graph: BindingGraph.Graph)
        (parents: Map<string, string>)
        (baseTree: Node<obj>)
        (before: BindingSources)
        (after: BindingSources)
        (prev: Node<obj>)
        =
        let readers =
            BindingGraph.dirty graph (changed before after)
            |> BindingGraph.sitesOf
            |> BindingGraph.readersOf

        let tree, pairs = resolve after readers (hot parents readers) baseTree prev

        let ops =
            pairs
            |> List.collect (fun (a, b) -> Fuaran.UI.OpStream.Replay.TreeOpDiff.diff a b)

        tree, ops, readers, pairs

// ─── The timing harness (FUARAN_STEP_COST=1) ────────────────────────────────

let private warmRuns, sampleRuns = 25, 51

/// Median wall time of `f` in milliseconds over `sampleRuns` after `warmRuns`.
let private timeMs (f: unit -> 'a) : float =
    for _ in 1..warmRuns do
        f () |> ignore

    [ for _ in 1..sampleRuns ->
          let sw = System.Diagnostics.Stopwatch.StartNew()
          f () |> ignore
          sw.Elapsed.TotalMilliseconds ]
    |> List.sort
    |> fun s -> s[List.length s / 2]

/// The patches a script lowers to, each fragment the node's canonical encoding,
/// so two scripts lower to equal patches only when they patch the same bytes.
let private canonicalRender (n: Node<obj>) : string = CanonicalJson.encodeNode n

let private boardServices = BoundedServices.createPermissive canonicalRender

/// One write on the bounded board: the whole step's stages, the counterfactual
/// channel-cone step, and the counterfactual row-aware cone over the league
/// tables a covered `DataGrid` would resolve.
let private measureWrite (rows: int) (write: BindingSources -> BindingSources) =
    let before = LiveBoard.store rows
    let after = write before
    let baseTree = LiveBoard.tree
    let prev = Resolve.resolveTree before baseTree

    // The whole step after the interpreter: re-resolve, diff, lower.
    let wholeStep () =
        let next = Resolve.resolveTree after baseTree
        let ops = Fuaran.UI.OpStream.Replay.TreeOpDiff.diff prev next
        next, ops, Lowering.lowerScript canonicalRender prev ops

    let next, ops, patches = wholeStep ()

    // The channel cone, over a graph built once per base tree and cached.
    let graph = Fuaran.UI.Renderer.BindingGraph.ofTree baseTree
    let parents = ConeStep.parents baseTree

    // The restricted step lowers what it diffed, as the whole step does.
    let coneStep (graph: Fuaran.UI.Renderer.BindingGraph.Graph) (parents: Map<string, string>) =
        let tree, coneOps, _, _ = ConeStep.step graph parents baseTree before after prev
        tree, Lowering.lowerScript canonicalRender prev coneOps

    let coneTree, coneOps, readers, conePairs =
        ConeStep.step graph parents baseTree before after prev

    let hot = ConeStep.hot parents readers

    let identical =
        CanonicalJson.encodeNode coneTree = CanonicalJson.encodeNode next
        && Lowering.lowerScript canonicalRender prev coneOps = patches

    // The row-aware cone, counterfactual: what resolving the league tables
    // costs if the bounded re-resolution covered a `DataGrid`, whole and
    // restricted to the sites the delta's touched rows belong to.
    let tBefore = LiveBoard.tablesOf before
    let tAfter = LiveBoard.tablesOf after
    let allSites = [ 0 .. LiveBoard.sites - 1 ]

    let rowAware () =
        let d = LiveBoard.delta tBefore tAfter
        LiveBoard.rowAwareSites tBefore tAfter d

    let touched = rowAware ()

    let wholeTables = LiveBoard.resolveTables after allSites
    let priorTables = LiveBoard.resolveTables before allSites

    // Sound only if every site outside the row-aware cone resolves as it did.
    let rowAwareSound =
        allSites
        |> List.forall (fun s -> Set.contains s touched || wholeTables[s] = priorTables[s])

    {| Nodes = Budget.treeCost System.Int32.MaxValue baseTree
       Ops = List.length ops
       Patches = List.length patches
       Resolve = timeMs (fun () -> Resolve.resolveTree after baseTree)
       Diff = timeMs (fun () -> Fuaran.UI.OpStream.Replay.TreeOpDiff.diff prev next)
       Lower = timeMs (fun () -> Lowering.lowerScript canonicalRender prev ops)
       Whole = timeMs wholeStep
       Readers = Set.count readers
       OuterReaders = List.length conePairs
       GraphBuild = timeMs (fun () -> Fuaran.UI.Renderer.BindingGraph.ofTree baseTree, ConeStep.parents baseTree)
       Cone = timeMs (fun () -> Fuaran.UI.Renderer.BindingGraph.dirty graph (ConeStep.changed before after))
       ResolveCone = timeMs (fun () -> ConeStep.resolve after readers hot baseTree prev)
       DiffCone =
        timeMs (fun () ->
            conePairs
            |> List.collect (fun (a, b) -> Fuaran.UI.OpStream.Replay.TreeOpDiff.diff a b))
       StepCached = timeMs (fun () -> coneStep graph parents)
       StepUncached =
        timeMs (fun () -> coneStep (Fuaran.UI.Renderer.BindingGraph.ofTree baseTree) (ConeStep.parents baseTree))
       Identical = identical
       TablesAll = timeMs (fun () -> LiveBoard.resolveTables after allSites)
       Delta = timeMs (fun () -> LiveBoard.delta tBefore tAfter)
       RowAwareDecide = timeMs rowAware
       TablesRowAware = timeMs (fun () -> LiveBoard.resolveTables after touched)
       TouchedSites = Set.count touched
       RowAwareSound = rowAwareSound |}

/// The full `BoundedDriver.step` for the one-key write, event to patches.
let private measureFullStep (rows: int) : float * int =
    let session =
        BoundedDriver.init boardServices (LiveBoard.store rows) (WireTree.ofDecoded LiveBoard.tree)

    let ev = clickEv "set-target"
    let _, out = BoundedDriver.step session ev
    timeMs (fun () -> BoundedDriver.step session ev), List.length out.Patches

/// Print the tables `docs/SERVER-DRIVEN-STEP-COST.md` records. Not a test: the
/// timings are evidence for the document, never an assertion.
let measureStepCost () =
    let writes rows =
        [ "one key (target-03)", LiveBoard.targetWrite
          "one order (site 05)", LiveBoard.orderWrite rows ]

    let results =
        [ for rows in [ 1000; 10000 ] do
              for name, write in writes rows -> rows, name, measureWrite rows write ]

    printfn "Bounded step, whole and channel cone (ms):"

    printfn
        "| rows | write | nodes | resolve | diff | lower | whole | ops / patches | readers (outermost) | graph build | cone (cached graph) | resolve (cone) | diff (cone) | step (cone, cached) | step (cone, uncached) | identical |"

    printfn "|---:|---|---:|---:|---:|---:|---:|---|---|---:|---:|---:|---:|---:|---:|---|"

    for rows, name, c in results do
        printfn
            "| %d | %s | %d | %.3f | %.3f | %.3f | %.3f | %d / %d | %d (%d) | %.3f | %.3f | %.3f | %.3f | %.3f | %.3f | %b |"
            rows
            name
            c.Nodes
            c.Resolve
            c.Diff
            c.Lower
            c.Whole
            c.Ops
            c.Patches
            c.Readers
            c.OuterReaders
            c.GraphBuild
            c.Cone
            c.ResolveCone
            c.DiffCone
            c.StepCached
            c.StepUncached
            c.Identical

    printfn ""
    printfn "League tables if a bounded step resolved a DataGrid (ms):"

    printfn
        "| rows | write | all 24 tables | delta (ordinal diff) | row-aware decide | row-aware tables | sites touched | sound |"

    printfn "|---:|---|---:|---:|---:|---:|---:|---|"

    for rows, name, c in results do
        printfn
            "| %d | %s | %.3f | %.3f | %.3f | %.3f | %d | %b |"
            rows
            name
            c.TablesAll
            c.Delta
            c.RowAwareDecide
            c.TablesRowAware
            c.TouchedSites
            c.RowAwareSound

    printfn ""
    printfn "Full BoundedDriver.step, one-key write (ms):"

    for rows in [ 1000; 10000 ] do
        let ms, patches = measureFullStep rows
        printfn "| %d | %.3f | %d patches |" rows ms patches

// ─── The structural legs (every gate) ───────────────────────────────────────

let private boardCone (inputs: Fuaran.UI.Renderer.BindingGraph.Input list) =
    Fuaran.UI.Renderer.BindingGraph.dirty (Fuaran.UI.Renderer.BindingGraph.ofTree LiveBoard.tree) inputs

/// The counterfactual restricted step on one board write — re-resolve the
/// write's cone, diff the outermost readers, lower — against the whole step.
let private coneMatchesWhole (write: BindingSources -> BindingSources) : bool =
    let before = LiveBoard.store 1000
    let after = write before
    let prev = Resolve.resolveTree before LiveBoard.tree
    let next = Resolve.resolveTree after LiveBoard.tree
    let ops = Fuaran.UI.OpStream.Replay.TreeOpDiff.diff prev next

    let coneTree, coneOps, _, _ =
        ConeStep.step
            (Fuaran.UI.Renderer.BindingGraph.ofTree LiveBoard.tree)
            (ConeStep.parents LiveBoard.tree)
            LiveBoard.tree
            before
            after
            prev

    CanonicalJson.encodeNode coneTree = CanonicalJson.encodeNode next
    && Lowering.lowerScript canonicalRender prev coneOps = Lowering.lowerScript canonicalRender prev ops

/// A readout showing the answer of a host capability, beside a button that
/// writes a state key nothing on the page reads.
let private invokeTree: Node<obj> =
    let answer = Fuaran.markdown "answer" "placeholder"

    Fuaran.dashboard
        "root"
        { Defaults.dashboard<obj> with
            Children =
                [ Fuaran.button
                      "set"
                      { Defaults.button<obj> with
                          OnClick = Some(Action.SetState("msg", Some(jv "x"), None)) }
                  { answer with
                      Kind =
                          NodeKind.Markdown(
                              { Citations = []
                                Text = TextSource.Bound(Binding.Invoke("count", [])) }
                          ) } ] }

[<Tests>]
let stepCostTests =
    testList
        "Phase 2822 — the bounded step on the live board"
        [ test "a one-key write's cone is site 3's target alone, and the verdict is exact" {
              match boardCone [ Fuaran.UI.Renderer.BindingGraph.Input.State(LiveBoard.targetKey 3) ] with
              | Fuaran.UI.Renderer.BindingGraph.Dirty.Exact sites ->
                  Expect.equal
                      (Fuaran.UI.Renderer.BindingGraph.readersOf sites)
                      (Set.singleton "site-03-target")
                      "the one reader of target-03"
              | other -> failtestf "expected an exact verdict, got %A" other
          }

          test "a shared-table write's cone is every league table, and its rows touch site 5 alone" {
              let readers =
                  boardCone [ Fuaran.UI.Renderer.BindingGraph.Input.State LiveBoard.ordersKey ]
                  |> Fuaran.UI.Renderer.BindingGraph.sitesOf
                  |> Fuaran.UI.Renderer.BindingGraph.readersOf

              Expect.equal
                  readers
                  (Set.ofList [ for site in 0 .. LiveBoard.sites - 1 -> sprintf "site-%02d-top" site ])
                  "the channel cone is all 24 league tables"

              let before = LiveBoard.store 1000
              let tBefore = LiveBoard.tablesOf before
              let tAfter = LiveBoard.tablesOf (LiveBoard.orderWrite 1000 before)

              Expect.equal
                  (LiveBoard.rowAwareSites tBefore tAfter (LiveBoard.delta tBefore tAfter))
                  (Set.singleton 5)
                  "the row-aware cone is site 5's table"
          }

          test "the bounded driver re-resolves no league table, so a shared-table write patches nothing" {
              // The fact the row-aware no-go stands on: the bounded re-resolution
              // passes a `DataGrid` through (`UiWitness.resolveOwnFields`), so the
              // write that moves site 5's top ten moves nothing a bounded step
              // shows. Goes red when the re-resolution covers a grid, which is
              // when the row-aware cone has something to restrict.
              let before = LiveBoard.store 1000
              let after = LiveBoard.orderWrite 1000 before
              let prev = Resolve.resolveTree before LiveBoard.tree
              let next = Resolve.resolveTree after LiveBoard.tree

              Expect.isEmpty (Fuaran.UI.OpStream.Replay.TreeOpDiff.diff prev next) "no op on the board"

              let moved =
                  [ 0 .. LiveBoard.sites - 1 ]
                  |> List.filter (fun site ->
                      LiveBoard.resolveTables before [ site ]
                      <> LiveBoard.resolveTables after [ site ])

              Expect.equal moved [ 5 ] "while the write did move site 5's top ten"
          }

          test "the counterfactual cone step is identical to the whole step on both board writes" {
              Expect.isTrue (coneMatchesWhole LiveBoard.targetWrite) "the one-key write"
              Expect.isTrue (coneMatchesWhole (LiveBoard.orderWrite 1000)) "the shared-table write"
          }

          test "an Invoke reader is in no write's cone, yet the whole re-resolve asks its invoker every step" {
              // The fact the channel cone's no-go stands on: the graph records no
              // read for a `Binding.Invoke`, whose answer can change with no
              // write at all (a `Deferred` turns `Ready`), while the whole
              // re-resolve asks the host again on every step. A cone-restricted
              // step would keep the answer it last showed; the whole step shows
              // the new one. Goes red when the graph names the read.
              let mutable asked = 0

              let store =
                  { empty with
                      CapabilityInvoker =
                          fun _ _ ->
                              asked <- asked + 1
                              Deferred.Ready(o (string asked)) }

              let session =
                  BoundedDriver.init (BoundedServices.createPermissive stubRender) store (WireTree.ofDecoded invokeTree)

              let askedAtInit = asked
              let _, out = BoundedDriver.step session (clickEv "set")

              Expect.isGreaterThan asked askedAtInit "the whole re-resolve asked the invoker again"
              Expect.isTrue (out.Patches |> List.exists (isReplaceOf "answer")) "and patched the new answer"

              Expect.equal
                  (Fuaran.UI.Renderer.BindingGraph.dirty
                      (Fuaran.UI.Renderer.BindingGraph.ofTree invokeTree)
                      [ Fuaran.UI.Renderer.BindingGraph.Input.State "msg" ])
                  (Fuaran.UI.Renderer.BindingGraph.Dirty.Exact Set.empty)
                  "while the write's cone is empty, and claimed exact"
          }

          test "the step cost harness runs when asked" {
              match System.Environment.GetEnvironmentVariable "FUARAN_STEP_COST" with
              | null
              | "" -> skiptest "set FUARAN_STEP_COST=1 to print the bounded step cost breakdown"
              | _ -> measureStepCost ()
          } ]
