namespace Fuaran.UI.OpStream.Abstractions

open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Ops
open Fuaran.UI.Ops.Types

// ============================================================================
//  The page layers fold (Phase 2551, WIRE_FORMAT §36).
//
//  A stored page is seen through layers: a platform default, a team's
//  arrangement over it, an individual's over that. Each layer is a named, ordered
//  op list over the page document — tree ops and the three sidecar ops (a
//  request set or removed, a parameter default changed) — and the page a reader
//  sees is the fold of every layer up to theirs, in order. The fold is ONE
//  semantics for every host that folds a page: pure, total, deterministic, and
//  byte-stable on both pipelines.
//
//  ── What a conflict is ───────────────────────────────────────────────────────
//  A later layer's op that would undo or contradict an EARLIER layer's act is
//  held, never applied over it and never silently dropped: the fold reports it,
//  naming both layers and the node or key, and continues. Four classes:
//  `MovedTwice` (two layers moving one node, or reordering one parent's
//  children), `NodeRemoved` (an op addressing a node an earlier layer removed),
//  `RequestRemoved` (a sidecar op removing a request an earlier layer removed)
//  and `RequestStillNamed` (a layer removing a request a node an earlier layer
//  — or the base — placed still names). A later layer re-stating an earlier
//  layer's value (a retitle, a request replaced, a default changed) is what a
//  layer is FOR, and is not a conflict.
//
//  ── What a refusal is ────────────────────────────────────────────────────────
//  Every prefix of the fold is a page some reader renders, so the base and each
//  layer's result is held to the rules a page is signed under: the codec's
//  binding rule (`PageDocument.validate`), the two page rules of the
//  validator's page-document mode and the projection rules
//  (`PageDocument.ruleDefects`, Phase 3014). The first
//  prefix that breaks one refuses the fold, naming the layer. So does a layer out of
//  principal order, a layer named twice, and an op its own layer cannot apply.
//
//  Here rather than beside `PageDocument` because the fold needs the op type,
//  the apply engine, the op decoder and the canonical op encoder, and this is
//  the lowest package holding all four. FSharp.Core + `Fuaran.Core` + the tier;
//  Fable-clean: no IO, no clock, no reflection.
// ============================================================================

/// Whose layer it is, which fixes where it folds: platform, then team, then
/// individual.
[<RequireQualifiedAccess>]
type PrincipalKind =
    | Platform
    | Team
    | Individual

/// One act of a layer.
[<RequireQualifiedAccess>]
type LayerOp =
    /// A tree op, applied by the tier's apply engine.
    | Tree of TreeOp<obj>
    /// The sidecar holds `request` at `key`, replacing any request there.
    | SetRequest of key: string * request: PageRequest
    /// The sidecar no longer holds `key`.
    | RemoveRequest of key: string
    /// Every `State` binding on key `name` and every `Filter` binding on
    /// `name` in the tree defaults to `value`.
    | SetParameterDefault of name: string * value: JVal

/// A named, ordered op list over a page document.
type PageLayer =
    { Name: string
      Principal: PrincipalKind
      Ops: LayerOp list }

/// A later layer's op held because it contradicts an earlier layer's act.
[<RequireQualifiedAccess>]
type LayerConflict =
    /// `layer` moves `nodeId` (or reorders its children) after `against` did.
    | MovedTwice of nodeId: string * layer: string * against: string
    /// `layer` addresses `nodeId`, which `against` removed.
    | NodeRemoved of nodeId: string * layer: string * against: string
    /// `layer` removes request `key`, which `against` already removed.
    | RequestRemoved of key: string * layer: string * against: string
    /// `layer` removes request `key`, which `nodeId` still names; `against` is
    /// the layer that placed that node, `None` when the base document did.
    | RequestStillNamed of key: string * nodeId: string * layer: string * against: string option

/// Why a fold was refused. A layer of `None` is the base document.
[<RequireQualifiedAccess>]
type FoldRefusal =
    /// A layer's name is empty or names an earlier layer too.
    | InvalidLayerName of layer: string
    /// `layer` is a `principal` layer after an `after` layer.
    | LayerOutOfOrder of layer: string * principal: PrincipalKind * after: PrincipalKind
    /// Op `index` of `layer` cannot be applied, for a reason no earlier layer
    /// caused: an apply-error code (`ApplyErrorCode.name`), or `RequestNotFound`,
    /// `RequestStillNamed`, `ParameterNotFound`, `ParameterValueRefused`.
    | OpRefused of layer: string * index: int * code: string * message: string
    /// The prefix up to `layer` is not a page document the codec accepts.
    | Invalid of layer: string option * PageRefusal
    /// The prefix up to `layer` breaks the page rules or the projection rules
    /// (`PageDocument.ruleDefects`): the page rules' defects in walk order, then
    /// the projection rules' by projection key.
    | PageRulesBroken of layer: string option * PreEmitValidate.PreEmitDefect list

/// The page a fold arrives at, and every op it held.
type FoldedPage =
    { Document: PageDocument
      Conflicts: LayerConflict list }

[<RequireQualifiedAccess>]
module PageLayers =

    /// The layers document's own kind and version.
    [<Literal>]
    let Kind = "pageLayers"

    [<Literal>]
    let Version = 1

    let principalName (p: PrincipalKind) : string =
        match p with
        | PrincipalKind.Platform -> "platform"
        | PrincipalKind.Team -> "team"
        | PrincipalKind.Individual -> "individual"

    let internal principalRank (p: PrincipalKind) : int =
        match p with
        | PrincipalKind.Platform -> 0
        | PrincipalKind.Team -> 1
        | PrincipalKind.Individual -> 2

    // ─── the wire form ───────────────────────────────────────────────────────

    let private parsed (text: string) : JVal =
        match Decoder.parse ReadOptions.strict text with
        | Ok j -> j
        | Error e -> failwithf "the canonical op encoder wrote text its own parser refuses: %s" e.Message

    let private opJson (op: LayerOp) : JVal =
        match op with
        | LayerOp.Tree t -> Canonical.typed "Tree" [ "op", parsed (CanonicalJson.encodeOp t) ]
        | LayerOp.SetRequest(key, request) ->
            Canonical.typed "SetRequest" [ "key", JStr key; "request", PageDocument.requestJson request ]
        | LayerOp.RemoveRequest key -> Canonical.typed "RemoveRequest" [ "key", JStr key ]
        | LayerOp.SetParameterDefault(name, value) ->
            Canonical.typed "SetParameterDefault" [ "name", JStr name; "value", value ]

    let private opsJson (ops: LayerOp list) : JVal = JArr(ops |> List.map opJson)

    let layerJson (layer: PageLayer) : JVal =
        JObj
            [ "name", JStr layer.Name
              "principal", JStr(principalName layer.Principal)
              "ops", opsJson layer.Ops ]

    /// The layers as one canonical document (`Rendering.CrossHost`).
    let encode (layers: PageLayer list) : string =
        Canonical.write
            Rendering.CrossHost
            (JObj
                [ "kind", JStr Kind
                  "version", JInt Version
                  "layers", JArr(layers |> List.map layerJson) ])

    /// The head a layer's ops stand at: SHA-256 over the canonical encoding of
    /// its `ops` array, in the `sha256:` form. What the fold records in the
    /// document's `provenance.opsHeads` under the layer's name.
    let head (layer: PageLayer) : string =
        Fuaran.Program.Bounded.ProgramWire.ContentAddressPrefix
        + Hash.sha256Hex (Canonical.write Rendering.CrossHost (opsJson layer.Ops))

    // ─── reading it back ─────────────────────────────────────────────────────

    let private nonEmpty: Decoder<string> =
        Decoder.str
        |> Decoder.andThen (fun s ->
            if s = "" then
                Error(RootDecodeCode.OutOfRange, "a non-empty string", "\"\"")
            else
                Ok s)

    let private principal: Decoder<PrincipalKind> =
        Decoder.oneOf
            [ "platform", PrincipalKind.Platform
              "team", PrincipalKind.Team
              "individual", PrincipalKind.Individual ]

    let private treeOp: Decoder<TreeOp<obj>> =
        fun el ->
            match JsonDecode.decodeOpJVal el with
            | Ok op -> Ok op
            | Error e ->
                Error(
                    DecodeError.make
                        DecodeCode.OutOfRange
                        "an op the tier's op decoder accepts"
                        (e.Code + " at " + e.Path + ": " + e.Message)
                )

    let private layerOp: Decoder<LayerOp> =
        Decoder.tagDispatch
            "$type"
            [ "Tree", Decoder.closed [ "$type"; "op" ] (Decoder.field "op" treeOp |> Decoder.map LayerOp.Tree)
              "SetRequest",
              Decoder.closed
                  [ "$type"; "key"; "request" ]
                  (Decoder.pair
                      (Decoder.field "key" nonEmpty)
                      (Decoder.field "request" PageDocument.requestDecoder)
                      (fun k r -> LayerOp.SetRequest(k, r)))
              "RemoveRequest",
              Decoder.closed [ "$type"; "key" ] (Decoder.field "key" nonEmpty |> Decoder.map LayerOp.RemoveRequest)
              "SetParameterDefault",
              Decoder.closed
                  [ "$type"; "name"; "value" ]
                  (Decoder.pair (Decoder.field "name" nonEmpty) (Decoder.field "value" Decoder.json) (fun n v ->
                      LayerOp.SetParameterDefault(n, v))) ]

    let private layer: Decoder<PageLayer> =
        Decoder.closed [ "name"; "ops"; "principal" ] (fun el ->
            Decoder.field "name" nonEmpty el
            |> Result.bind (fun name ->
                Decoder.field "principal" principal el
                |> Result.bind (fun p ->
                    Decoder.field "ops" (Decoder.list layerOp) el
                    |> Result.map (fun ops ->
                        { Name = name
                          Principal = p
                          Ops = ops }))))

    let private document: Decoder<PageLayer list> =
        fun el ->
            // `kind` and `version` first, as the page document reads its own.
            Decoder.field "kind" Decoder.str el
            |> Result.bind (fun kind ->
                if kind <> Kind then
                    Error(
                        DecodeError.under
                            (PathSegment.Key "kind")
                            (DecodeError.make DecodeCode.UnknownTag ("'" + Kind + "'") ("'" + kind + "'"))
                    )
                else
                    Decoder.field "version" Decoder.int el)
            |> Result.bind (fun version ->
                if version <> Version then
                    Error(
                        DecodeError.under
                            (PathSegment.Key "version")
                            (DecodeError.make DecodeCode.OutOfRange (string Version) (string version))
                    )
                else
                    Decoder.members [ "kind"; "layers"; "version" ] el)
            |> Result.bind (fun () -> Decoder.field "layers" (Decoder.list layer) el)

    /// Read a layers document: one version, every undeclared member refused,
    /// each tree op through the tier's op decoder, each request through the page
    /// document's request codec. Whether the layers fold is the fold's question.
    let decode (json: string) : Result<PageLayer list, DecodeError> =
        Decoder.parse ReadOptions.strict json |> Result.bind document

    // ─── the report's wire form ──────────────────────────────────────────────

    /// A conflict as the specification's corpus writes it.
    let conflictJson (c: LayerConflict) : JVal =
        match c with
        | LayerConflict.MovedTwice(nodeId, layer, against) ->
            JObj
                [ "conflict", JStr "MovedTwice"
                  "nodeId", JStr nodeId
                  "layer", JStr layer
                  "against", JStr against ]
        | LayerConflict.NodeRemoved(nodeId, layer, against) ->
            JObj
                [ "conflict", JStr "NodeRemoved"
                  "nodeId", JStr nodeId
                  "layer", JStr layer
                  "against", JStr against ]
        | LayerConflict.RequestRemoved(key, layer, against) ->
            JObj
                [ "conflict", JStr "RequestRemoved"
                  "key", JStr key
                  "layer", JStr layer
                  "against", JStr against ]
        | LayerConflict.RequestStillNamed(key, nodeId, layer, against) ->
            JObj(
                [ "conflict", JStr "RequestStillNamed"
                  "key", JStr key
                  "nodeId", JStr nodeId
                  "layer", JStr layer ]
                @ (against |> Option.map (fun a -> "against", JStr a) |> Option.toList)
            )

    let private pageRefusalJson (r: PageRefusal) : JVal =
        match r with
        | PageRefusal.Malformed e ->
            JObj
                [ "refusal", JStr "Malformed"
                  "code", JStr(DecodeError.codeName e.Code)
                  "path", JStr(DecodePath.render e.Path) ]
        | PageRefusal.Unbound defects ->
            JObj
                [ "refusal", JStr "Unbound"
                  "defects",
                  JArr(
                      defects
                      |> List.map (fun d ->
                          match d with
                          | PageDocumentDefect.DanglingRequestKey(nodeId, key) ->
                              JObj [ "defect", JStr "DanglingRequestKey"; "nodeId", JStr nodeId; "key", JStr key ]
                          | PageDocumentDefect.UnnamedRequest key ->
                              JObj [ "defect", JStr "UnnamedRequest"; "key", JStr key ])
                  ) ]

    let private defectJson (d: PreEmitValidate.PreEmitDefect) : JVal =
        let code, _, _ = PreEmitValidate.describe d

        match d with
        | PreEmitValidate.PreEmitDefect.PageSourceNotRequest(nodeId, _, slot, _)
        | PreEmitValidate.PreEmitDefect.PageInlineRows(nodeId, _, slot) ->
            JObj [ "code", JStr code; "nodeId", JStr nodeId; "slot", JStr slot ]
        | _ -> JObj [ "code", JStr code ]

    let private layerMember (layer: string option) : (string * JVal) list =
        layer |> Option.map (fun l -> "layer", JStr l) |> Option.toList

    /// A refusal as the specification's corpus writes it. Apply-error and
    /// defect messages are the reference's prose and are not written; codes,
    /// layers, indices, nodes and slots are.
    let refusalJson (r: FoldRefusal) : JVal =
        match r with
        | FoldRefusal.InvalidLayerName layer -> JObj [ "refusal", JStr "InvalidLayerName"; "layer", JStr layer ]
        | FoldRefusal.LayerOutOfOrder(layer, p, after) ->
            JObj
                [ "refusal", JStr "LayerOutOfOrder"
                  "layer", JStr layer
                  "principal", JStr(principalName p)
                  "after", JStr(principalName after) ]
        | FoldRefusal.OpRefused(layer, index, code, _) ->
            JObj
                [ "refusal", JStr "OpRefused"
                  "layer", JStr layer
                  "index", JInt index
                  "code", JStr code ]
        | FoldRefusal.Invalid(layer, r) ->
            JObj([ "refusal", JStr "Invalid"; "page", pageRefusalJson r ] @ layerMember layer)
        | FoldRefusal.PageRulesBroken(layer, defects) ->
            JObj(
                [ "refusal", JStr "PageRulesBroken"
                  "defects", JArr(defects |> List.map defectJson) ]
                @ layerMember layer
            )

    // ─── the tree, as the fold reads it ──────────────────────────────────────

    let rec internal idsOf (n: Node<'Msg>) : string list =
        n.Id :: (NodeChildren.children NodeChildren.Reach.keyed n |> List.collect idsOf)

    /// Every node id an op writes in place (the vertical ops' targets).
    let rec internal rewritten (op: TreeOp<obj>) : string list =
        match op with
        | TreeOp.EditNode(NodeId id, _)
        | TreeOp.UpdateProp(NodeId id, _, _)
        | TreeOp.ReplaceBinding(NodeId id, _, _)
        | TreeOp.UpdateStyle(NodeId id, _)
        | TreeOp.PatchStyle(NodeId id, _)
        | TreeOp.UpdateState(NodeId id, _)
        | TreeOp.UpdateAccessibility(NodeId id, _)
        | TreeOp.UpdateTooltip(NodeId id, _)
        | TreeOp.AppendText(NodeId id, _) -> [ id ]
        | TreeOp.Batch ops -> ops |> List.collect rewritten
        | TreeOp.InsertChild _
        | TreeOp.RemoveNode _
        | TreeOp.MoveNode _
        | TreeOp.ReorderChildren _
        | TreeOp.ReplaceRoot _ -> []

    /// What an op moves, keyed so a node moved and a parent reordered are told
    /// apart: `node:<id>` for a `MoveNode`, `children:<id>` for a `ReorderChildren`.
    let rec internal movements (op: TreeOp<obj>) : (string * string) list =
        match op with
        | TreeOp.MoveNode(NodeId id, _) -> [ "node:" + id, id ]
        | TreeOp.ReorderChildren(NodeId id, _) -> [ "children:" + id, id ]
        | TreeOp.Batch ops -> ops |> List.collect movements
        | _ -> []

    /// Rewrite every `State` binding on `name` and every `Filter` binding on
    /// `name` to default to `value`, over the tree's canonical JSON. A `Call`'s
    /// `into` target is a write, not a read, and is skipped; a `Switch` reading
    /// the key through its `stateKey` shorthand is written out in full. Answers
    /// how many readers were rewritten.
    let internal withParameterDefault (name: string) (value: JVal) (tree: JVal) : JVal * int =
        let mutable count = 0

        let setDefault (members: (string * JVal) list) =
            count <- count + 1

            (members |> List.filter (fun (k, _) -> k <> "defaultValue"))
            @ [ "defaultValue", value ]

        let rec walk (j: JVal) : JVal =
            match j with
            | JArr items -> JArr(items |> List.map walk)
            | JObj members ->
                let tag =
                    members
                    |> List.tryPick (fun (k, v) ->
                        match k, v with
                        | "$type", JStr t -> Some t
                        | _ -> None)

                let named (field: string) =
                    members |> List.exists (fun (k, v) -> k = field && v = JStr name)

                let members' =
                    match tag with
                    | Some "State" when named "key" -> setDefault members
                    | Some "Filter" when named "name" -> setDefault members
                    | Some "Switch" when named "stateKey" ->
                        count <- count + 1

                        (members |> List.filter (fun (k, _) -> k <> "stateKey"))
                        @ [ "on", JObj [ "$type", JStr "State"; "key", JStr name; "defaultValue", value ] ]
                    | _ -> members

                JObj(
                    members'
                    |> List.map (fun (k, v) ->
                        match tag, k with
                        | Some "Call", "into" -> k, v
                        | _ -> k, walk v)
                )
            | other -> other

        let result = walk tree
        result, count

[<RequireQualifiedAccess>]
module PageDocument =

    type private Fold =
        {
            Doc: PageDocument
            Held: LayerConflict list
            /// node id -> the layer that removed it.
            RemovedBy: Map<string, string>
            /// movement key -> the layer that last made it.
            MovedBy: Map<string, string>
            /// request key -> the layer that removed it.
            RequestRemovedBy: Map<string, string>
            /// node id -> the layer that last inserted or rewrote it.
            PlacedBy: Map<string, string>
        }

    let private refusedOp layer index code message =
        Error(FoldRefusal.OpRefused(layer, index, code, message))

    /// The conflicts a tree op of `layer` meets, checked against what earlier
    /// layers did. `present` is the tree's id set, grown through a batch by what
    /// its members insert.
    let private treeConflicts (state: Fold) (layer: string) (op: TreeOp<obj>) : LayerConflict list =
        let rec go (present: Set<string>) (op: TreeOp<obj>) : Set<string> * LayerConflict list =
            match op with
            | TreeOp.Batch ops ->
                ops
                |> List.fold
                    (fun (present, acc) inner ->
                        let present', found = go present inner
                        present', acc @ found)
                    (present, [])
            | _ ->
                let removed =
                    TreeOp.targets op
                    |> List.choose (fun (NodeId id) ->
                        if Set.contains id present then
                            None
                        else
                            match Map.tryFind id state.RemovedBy with
                            | Some by when by <> layer -> Some(LayerConflict.NodeRemoved(id, layer, by))
                            | _ -> None)

                let moved =
                    PageLayers.movements op
                    |> List.choose (fun (key, id) ->
                        match Map.tryFind key state.MovedBy with
                        | Some by when by <> layer -> Some(LayerConflict.MovedTwice(id, layer, by))
                        | _ -> None)

                let inserted = TreeOp.inserted op |> List.collect PageLayers.idsOf |> Set.ofList

                Set.union present inserted, removed @ moved

        go (PageLayers.idsOf state.Doc.Tree |> Set.ofList) op |> snd

    let private applyTree (state: Fold) (layer: string) (index: int) (op: TreeOp<obj>) : Result<Fold, FoldRefusal> =
        match treeConflicts state layer op with
        | [] ->
            match Apply.apply op state.Doc.Tree with
            | Error e -> refusedOp layer index (ApplyErrorCode.name e.Code) e.Message
            | Ok tree ->
                let before = PageLayers.idsOf state.Doc.Tree |> Set.ofList
                let after = PageLayers.idsOf tree |> Set.ofList
                let gone = Set.difference before after
                let added = Set.difference after before

                let mark (by: Map<string, string>) ids =
                    ids |> Seq.fold (fun m id -> Map.add id layer m) by

                Ok
                    { state with
                        Doc = { state.Doc with Tree = tree }
                        RemovedBy = mark (added |> Seq.fold (fun m id -> Map.remove id m) state.RemovedBy) gone
                        MovedBy = PageLayers.movements op |> List.map fst |> mark state.MovedBy
                        PlacedBy =
                            mark
                                (gone |> Seq.fold (fun m id -> Map.remove id m) state.PlacedBy)
                                (Seq.append
                                    added
                                    (PageLayers.rewritten op |> List.filter (fun id -> Set.contains id after))) }
        | found -> Ok { state with Held = state.Held @ found }

    let private applyOp (layer: string) (state: Fold) (index: int, op: LayerOp) : Result<Fold, FoldRefusal> =
        let doc = state.Doc

        match op with
        | LayerOp.Tree t -> applyTree state layer index t
        | LayerOp.SetRequest(key, request) ->
            Ok
                { state with
                    Doc =
                        { doc with
                            Requests = Map.add key request doc.Requests }
                    RequestRemovedBy = Map.remove key state.RequestRemovedBy }
        | LayerOp.RemoveRequest key when not (Map.containsKey key doc.Requests) ->
            match Map.tryFind key state.RequestRemovedBy with
            | Some by when by <> layer ->
                Ok
                    { state with
                        Held = state.Held @ [ LayerConflict.RequestRemoved(key, layer, by) ] }
            | _ -> refusedOp layer index "RequestNotFound" ("the sidecar holds no request '" + key + "'")
        | LayerOp.RemoveRequest key ->
            match
                Fuaran.UI.PageDocument.queryReads doc.Tree
                |> List.tryFind (fun (_, k) -> k = key)
            with
            | Some(nodeId, _) ->
                match Map.tryFind nodeId state.PlacedBy with
                | Some by when by = layer ->
                    refusedOp
                        layer
                        index
                        "RequestStillNamed"
                        ("node '" + nodeId + "', which this layer placed, still names '" + key + "'")
                | against ->
                    Ok
                        { state with
                            Held = state.Held @ [ LayerConflict.RequestStillNamed(key, nodeId, layer, against) ] }
            | None ->
                Ok
                    { state with
                        Doc =
                            { doc with
                                Requests = Map.remove key doc.Requests }
                        RequestRemovedBy = Map.add key layer state.RequestRemovedBy }
        | LayerOp.SetParameterDefault(name, value) ->
            match PageLayers.withParameterDefault name value (Generated.encodeNodeJson doc.Tree) with
            | _, 0 -> refusedOp layer index "ParameterNotFound" ("no State or Filter binding reads '" + name + "'")
            | json, _ ->
                match Generated.decodeNode (Canonical.write Rendering.CrossHost json) with
                | Ok tree ->
                    Ok
                        { state with
                            Doc = { doc with Tree = tree } }
                | Error e -> refusedOp layer index "ParameterValueRefused" (DecodeError.describe e)

    /// The rules over one prefix of the fold — the rules a page is signed under
    /// (`SignedPage.sign`): the codec's binding rule, then the page-document
    /// rules (`PageDocument.ruleDefects`: FUARAN166 / FUARAN167, and the
    /// projection rules FUARAN181–183, FUARAN220–222).
    let private check (layer: string option) (doc: PageDocument) : Result<unit, FoldRefusal> =
        match Fuaran.UI.PageDocument.validate doc with
        | Error r -> Error(FoldRefusal.Invalid(layer, r))
        | Ok() ->
            match Fuaran.UI.PageDocument.ruleDefects doc with
            | [] -> Ok()
            | defects -> Error(FoldRefusal.PageRulesBroken(layer, defects))

    let private order (layers: PageLayer list) : Result<unit, FoldRefusal> =
        let rec go (seen: Set<string>) (last: PrincipalKind) (rest: PageLayer list) =
            match rest with
            | [] -> Ok()
            | l :: tail ->
                if l.Name = "" || Set.contains l.Name seen then
                    Error(FoldRefusal.InvalidLayerName l.Name)
                elif PageLayers.principalRank l.Principal < PageLayers.principalRank last then
                    Error(FoldRefusal.LayerOutOfOrder(l.Name, l.Principal, last))
                else
                    go (Set.add l.Name seen) l.Principal tail

        go Set.empty PrincipalKind.Platform layers

    /// Fold `layers` over `base`, in order: each layer's ops applied in turn, an
    /// op that contradicts an earlier layer's act held and reported, the base and
    /// every layer's result held to the page rules, and each layer's head
    /// (`PageLayers.head`) recorded in the provenance's `opsHeads` under its
    /// name. The provenance is otherwise the base's: the fold reads no clock and
    /// names no author. Deterministic: the same inputs fold to the same bytes on
    /// every host.
    let foldLayers (layers: PageLayer list) (``base``: PageDocument) : Result<FoldedPage, FoldRefusal> =
        let start =
            { Doc = ``base``
              Held = []
              RemovedBy = Map.empty
              MovedBy = Map.empty
              RequestRemovedBy = Map.empty
              PlacedBy = Map.empty }

        let foldLayer (state: Fold) (layer: PageLayer) : Result<Fold, FoldRefusal> =
            layer.Ops
            |> List.indexed
            |> List.fold (fun acc op -> acc |> Result.bind (fun s -> applyOp layer.Name s op)) (Ok state)
            |> Result.bind (fun s ->
                let doc =
                    { s.Doc with
                        Provenance =
                            { s.Doc.Provenance with
                                OpsHeads = Map.add layer.Name (PageLayers.head layer) s.Doc.Provenance.OpsHeads } }

                check (Some layer.Name) doc |> Result.map (fun () -> { s with Doc = doc }))

        order layers
        |> Result.bind (fun () -> check None ``base``)
        |> Result.bind (fun () ->
            layers
            |> List.fold (fun acc l -> acc |> Result.bind (fun s -> foldLayer s l)) (Ok start))
        |> Result.map (fun s -> { Document = s.Doc; Conflicts = s.Held })
