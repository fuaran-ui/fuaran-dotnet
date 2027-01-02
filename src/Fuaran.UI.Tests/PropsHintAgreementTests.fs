module Fuaran.UI.Tests.PropsHintAgreement

// ============================================================================
//  getNodeState's props block agrees with the UpdateProp hint (Phase 2967
//  finding F8).
//
//  `Tools.extractProps` reports a node's current VALUES, so it cannot be
//  derived from `Introspect.availableFields`, which is a list of names: the
//  values are read per kind without reflection (the package is Fable-portable).
//  What the two must agree on is checked here instead, over every node of the
//  canonical corpus:
//
//   1. Every props entry is a field the hint advertises, an action slot (its
//      type hint names an `Action<'Msg>`), or one of the read-only peeks
//      declared below (a count, a length, a node id). A field that leaves the
//      hint while getNodeState still reports it, or a new entry that is neither
//      a field nor a declared peek, fails.
//   2. No declared peek shadows an advertised field: a peek's name is a reading,
//      and a name the hint offers for UpdateProp is a field.
//   3. The field entries follow the hint's order, as `PropEntry`'s
//      determinism contract states.
//
//  The converse (every advertised field is reported) is not claimed: the props
//  block reports a subset of a kind's members.
// ============================================================================

open System.IO
open Expecto
open Fuaran.UI.Types
open Fuaran.UI.Ops
open Fuaran.UI.AiTools.Types
open Fuaran.UI.AiTools

/// The read-only peeks `extractProps` reports beside a kind's fields, by kind
/// name: derived readings an agent cannot write back under that name.
let private peeks: Map<string, string list> =
    Map.ofList
        [ "Button", [ "MenuCount" ]
          "Chart", [ "SeriesColumns" ]
          "CodeBlock", [ "CodeLength"; "HighlightLineCount" ]
          "Custom", [ "ContentHashAlgorithm"; "ContentHashStrictness"; "ExposedNodeIdCount" ]
          "Drawing", [ "ShapeCount" ]
          "ErrorBoundary", [ "ChildNodeId"; "FallbackNodeId" ]
          "Filters", [ "FilterCount" ]
          "FragmentDecl", [ "FragmentName"; "BodyNodeId" ]
          "FragmentRef", [ "FragmentName" ]
          "Grid", [ "ColumnCount"; "HeaderCount"; "RowCount" ]
          "List", [ "ItemCount" ]
          "Math", [ "SourceLength" ]
          "Mount", [ "ChannelDirection"; "MessageShape"; "CapabilityCount" ]
          "Switch", [ "On"; "MatchValues"; "PredicateCases"; "DefaultNodeId" ]
          "Tree", [ "RootCount"; "TotalCount" ] ]

/// Every node of every decodable corpus fixture, with its root.
let private samples () : (Node<obj> * Node<obj>) list =
    match
        Fuaran.Tests.CorpusRoot.tryFind ()
        |> Option.map (fun root -> Path.Combine(root, "nodes"))
        |> Option.filter Directory.Exists
    with
    | None -> []
    | Some dir ->
        Directory.GetFiles(dir, "*.json")
        |> Array.toList
        |> List.collect (fun path ->
            match JsonDecode.decodeNodeObj (File.ReadAllText path) with
            | Error _ -> []
            | Ok root ->
                Introspect.allNodeIds root
                |> List.choose (fun id -> Introspect.findNode id root)
                |> List.map (fun node -> node, root))

let private isAction (entry: PropEntry) : bool =
    entry.TypeHint |> Option.exists (fun hint -> hint.Contains "Action<")

[<Tests>]
let propsHintAgreementTests =
    testList
        "getNodeState props agree with the UpdateProp hint"
        [ test "every props entry is an advertised field, an action slot or a declared peek, in the hint's order" {
              let samples = samples ()

              Expect.isGreaterThan
                  (samples
                   |> List.map (fun (node, _) -> Introspect.kindName node.Kind)
                   |> List.distinct
                   |> List.length)
                  30
                  "expected the corpus to reach at least 30 kinds (guard against a vacuous pass)"

              let failures =
                  samples
                  |> List.collect (fun (node, root) ->
                      let kind = Introspect.kindName node.Kind
                      let fields = Introspect.availableFields node.Kind
                      let declared = peeks |> Map.tryFind kind |> Option.defaultValue []

                      match Tools.getNodeState Seams.emptyContext [ IncludeKey.Props ] root (NodeId node.Id) with
                      | Error err -> [ $"  {kind} ({node.Id}): getNodeState failed: %A{err}" ]
                      | Ok state ->
                          let props = state.Props |> Option.defaultValue []

                          let unknown =
                              props
                              |> List.filter (fun entry ->
                                  not (isAction entry)
                                  && not (List.contains entry.Name fields)
                                  && not (List.contains entry.Name declared))
                              |> List.map (fun entry ->
                                  $"  {kind}.{entry.Name} — reported by getNodeState, neither advertised nor a declared peek")

                          let shadowing =
                              declared
                              |> List.filter (fun name -> List.contains name fields)
                              |> List.map (fun name ->
                                  $"  {kind}.{name} — declared a peek, but the hint advertises it")

                          let fieldOrder =
                              props
                              |> List.map _.Name
                              |> List.filter (fun name -> List.contains name fields)
                              |> List.map (fun name -> List.findIndex ((=) name) fields)

                          let order =
                              if fieldOrder = List.sort fieldOrder then
                                  []
                              else
                                  [ $"  {kind} — field entries out of the hint's order" ]

                          unknown @ shadowing @ order)
                  |> List.distinct

              if not failures.IsEmpty then
                  failtestf
                      "getNodeState's props block disagrees with Introspect.availableFields:\n%s"
                      (String.concat "\n" failures)
          } ]
