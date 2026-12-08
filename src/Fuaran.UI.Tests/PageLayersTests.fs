module Fuaran.UI.Tests.PageLayersTests

// ============================================================================
//  Phase 2551 - the page layers fold.
//
//  Platform, team and individual layers fold as ordered op lists over a page
//  document (WIRE_FORMAT §36). These tests pin the layers codec (a canonical
//  document round-trips byte-identically), the fold (a three-layer fold's
//  answer stated by hand, not read back from the implementation), each conflict
//  class naming both layers and the node or key, each refusal naming its layer,
//  and the `page-layers/` corpus family, which this suite emits with
//  `FUARAN_REGEN=1` and otherwise compares byte for byte. The Fable leg of the
//  same vectors is law 11 of `tests/fable-laws`.
// ============================================================================

open System
open System.IO
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.OpStream.Abstractions

// ─── authored cases ──────────────────────────────────────────────────────────

let private provenance =
    """{"author":"platform-admin","at":"2026-11-01T09:00:00Z","seededFrom":"sales/overview@1.0.0"}"""

let private rangeSelect =
    """{"id":"range","kind":{"$type":"Select","label":"Range","source":{"$type":"Static","value":[{"label":"30 days","value":"30"},{"label":"7 days","value":"7"}]},"value":{"$type":"State","defaultValue":"30","key":"range"}}}"""

let private revenueToday =
    """{"id":"revenue-today","kind":{"$type":"Metric","label":"Revenue today","value":{"$type":"Query","name":"revenue-today"}}}"""

let private revenueTrend =
    """{"id":"revenue-trend","kind":{"$type":"Chart","kind":"Line","source":{"$type":"Query","dependsOn":["range"],"name":"revenue-by-store"},"title":"Revenue by store","xField":"day","yFields":["revenue"]}}"""

let private section (id: string) (children: string list) =
    sprintf
        """{"id":"%s","kind":{"$type":"Box","children":[%s],"layout":{"$type":"Flex","direction":"Vertical"},"role":"Group"}}"""
        id
        (String.concat "," children)

let private presentation (metric: string) (dependsOn: string option) =
    sprintf
        """{%s"kind":"presentation","payload":{"metrics":["%s"],"tableId":"sales.store"}}"""
        (dependsOn
         |> Option.map (sprintf "\"dependsOn\":[\"%s\"],")
         |> Option.defaultValue "")
        metric

/// The seed: a range selector, an overview section holding today's revenue and
/// a detail section holding the trend, each data-bearing node on its request.
let basePage =
    sprintf
        """{"kind":"pageDocument","version":1,"tree":%s,"requests":{"revenue-today":%s,"revenue-by-store":%s},"provenance":%s}"""
        (section
            "page"
            [ rangeSelect
              section "overview" [ revenueToday ]
              section "detail" [ revenueTrend ] ])
        (presentation "revenue" None)
        (presentation "revenue" (Some "range"))
        provenance

let private ordersToday =
    """{"id":"orders-today","kind":{"$type":"Metric","label":"Orders today","value":{"$type":"Query","name":"orders-today"}}}"""

let private inlineChart =
    """{"id":"inline-chart","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Static","value":[{"day":"Mon","revenue":10}]},"xField":"day","yFields":["revenue"]}}"""

let private tree (op: string) =
    sprintf """{"$type":"Tree","op":%s}""" op

let private updateLabel (target: string) (label: string) =
    tree (sprintf """{"$type":"UpdateProp","path":"Label","target":"%s","value":"%s"}""" target label)

let private insertChild (parent: string) (child: string) =
    tree (sprintf """{"$type":"InsertChild","child":%s,"parentId":"%s"}""" child parent)

let private moveNode (target: string) (parent: string) =
    tree (sprintf """{"$type":"MoveNode","newParentId":"%s","target":"%s"}""" parent target)

let private removeNode (target: string) =
    tree (sprintf """{"$type":"RemoveNode","target":"%s"}""" target)

let private reorder (parent: string) (order: string list) =
    tree (
        sprintf
            """{"$type":"ReorderChildren","newOrder":[%s],"parentId":"%s"}"""
            (order |> List.map (sprintf "\"%s\"") |> String.concat ",")
            parent
    )

let private setRequest (key: string) (request: string) =
    sprintf """{"$type":"SetRequest","key":"%s","request":%s}""" key request

let private removeRequest (key: string) =
    sprintf """{"$type":"RemoveRequest","key":"%s"}""" key

let private setDefault (name: string) (value: string) =
    sprintf """{"$type":"SetParameterDefault","name":"%s","value":%s}""" name value

let private layer (name: string) (principal: string) (ops: string list) =
    sprintf """{"name":"%s","ops":[%s],"principal":"%s"}""" name (String.concat "," ops) principal

let private layersOf (layers: string list) =
    sprintf """{"kind":"pageLayers","layers":[%s],"version":1}""" (String.concat "," layers)

/// The three-layer fold: the platform retitles a metric; the team adds an
/// orders metric on a request of its own and moves the trend into the
/// overview; the individual narrows the range and puts orders first.
let threeLayers =
    layersOf
        [ layer "platform" "platform" [ updateLabel "revenue-today" "Revenue so far today" ]
          layer
              "team"
              "team"
              [ setRequest "orders-today" (presentation "orders" None)
                insertChild "overview" ordersToday
                moveNode "revenue-trend" "overview" ]
          layer
              "individual"
              "individual"
              [ setDefault "range" "\"7\""
                reorder "overview" [ "orders-today"; "revenue-today"; "revenue-trend" ] ] ]

/// A team's removal of today's revenue, its node and its request together.
let private teamRemovesRevenue =
    layer "team" "team" [ removeNode "revenue-today"; removeRequest "revenue-today" ]

let private accepts =
    [ "three-layers", threeLayers
      "remove-block-and-its-request",
      layersOf [ layer "team" "team" [ removeNode "revenue-today"; removeRequest "revenue-today" ] ] ]

let private conflicts =
    [ "moved-twice",
      layersOf
          [ layer "team" "team" [ moveNode "revenue-trend" "overview" ]
            layer "individual" "individual" [ moveNode "revenue-trend" "page" ] ]
      "node-removed",
      layersOf
          [ teamRemovesRevenue
            layer "individual" "individual" [ updateLabel "revenue-today" "Mine" ] ]
      "request-removed",
      layersOf
          [ teamRemovesRevenue
            layer "individual" "individual" [ removeNode "revenue-today"; removeRequest "revenue-today" ] ]
      "request-still-named-by-the-base", layersOf [ layer "individual" "individual" [ removeRequest "revenue-today" ] ]
      "request-still-named-by-a-layer",
      layersOf
          [ layer
                "team"
                "team"
                [ setRequest "orders-today" (presentation "orders" None)
                  insertChild "overview" ordersToday ]
            layer "individual" "individual" [ removeRequest "orders-today" ] ] ]

let private rejects =
    [ "inline-rows", layersOf [ layer "individual" "individual" [ insertChild "overview" inlineChart ] ]
      "request-no-node-names", layersOf [ layer "team" "team" [ setRequest "orphan" (presentation "revenue" None) ] ]
      "op-on-no-node", layersOf [ layer "platform" "platform" [ updateLabel "nowhere" "x" ] ]
      "parameter-no-binding-reads", layersOf [ layer "team" "team" [ setDefault "region" "\"uk\"" ] ]
      "out-of-order", layersOf [ layer "team" "team" []; layer "platform" "platform" [] ]
      "layer-named-twice", layersOf [ layer "team" "team" []; layer "team" "team" [] ] ]

// ─── helpers ─────────────────────────────────────────────────────────────────

let private decodeDoc (json: string) : PageDocument =
    match PageDocument.decode json with
    | Ok doc -> doc
    | Error e -> failwithf "the page did not decode: %A" e

let private decodeLayers (json: string) : PageLayer list =
    match PageLayers.decode json with
    | Ok layers -> layers
    | Error e -> failwithf "the layers did not decode: %s" (DecodeError.render e)

let private fold (layers: string) : Result<FoldedPage, FoldRefusal> =
    PageDocument.foldLayers (decodeLayers layers) (decodeDoc basePage)

let private folded (layers: string) : FoldedPage =
    match fold layers with
    | Ok f -> f
    | Error r -> failwithf "the fold was refused: %s" (Canonical.write Rendering.CrossHost (PageLayers.refusalJson r))

let private refused (layers: string) : FoldRefusal =
    match fold layers with
    | Ok f -> failwithf "the fold was ACCEPTED: %s" (PageDocument.encode f.Document)
    | Error r -> r

let private ids (n: Node<'Msg>) : string list =
    NodeChildren.children NodeChildren.Reach.keyed n |> List.map (fun c -> c.Id)

let rec private find (id: string) (n: Node<'Msg>) : Node<'Msg> option =
    if n.Id = id then
        Some n
    else
        NodeChildren.children NodeChildren.Reach.keyed n |> List.tryPick (find id)

let private nodeJson (doc: PageDocument) (id: string) : string =
    match find id doc.Tree with
    | Some n -> Generated.encodeNode n
    | None -> failwithf "no node '%s'" id

// ─── the corpus family ───────────────────────────────────────────────────────

/// The `page-layers/` family (WIRE_FORMAT §36.6), computed by the reference.
module Vectors =

    let FamilyDir = "page-layers"
    let FileName = "page-layers-vectors.json"

    let private description =
        "The page layers fold (WIRE_FORMAT.md 36, Phase 2551). SELF-ENUMERATED (27.7): page-layers/manifest.json names this file, so the directory is one corpus family, page-layers. Emitted by the reference host (fuaran-dotnet: FUARAN_REGEN=1 over Fuaran.UI.Tests); the inputs are authored there and every answer is the reference's. Every vector holds base (a canonical page document, 32) and layers (a canonical layers document, 36.1). Decode both; layers must re-encode byte-identically. accept and conflict: fold the layers over the base (36.2-36.4); the folded document's canonical bytes must equal expected, and the held ops must equal conflicts, in fold order (36.3; empty for accept). reject: the fold must be refused with expected (36.4: the refusal, its layer when it names one, and its code, index, principals or page refusal as written)."

    let private foldedJson (id: string) (layers: string) : JVal list =
        let f = folded layers

        [ "id", JStr id
          "base", JStr(PageDocument.encode (decodeDoc basePage))
          "layers", JStr(PageLayers.encode (decodeLayers layers))
          "expected", JStr(PageDocument.encode f.Document)
          "conflicts", JArr(f.Conflicts |> List.map PageLayers.conflictJson) ]
        |> fun members -> [ JObj members ]

    /// The whole family file, as the reference computes it.
    let emit () : string =
        let accept =
            accepts
            |> List.collect (fun (id, layers) ->
                match folded layers with
                | f when not (List.isEmpty f.Conflicts) -> failwithf "%s: an accept vector held ops" id
                | _ -> foldedJson id layers)

        let conflict =
            conflicts
            |> List.collect (fun (id, layers) ->
                match folded layers with
                | f when List.isEmpty f.Conflicts -> failwithf "%s: a conflict vector held nothing" id
                | _ -> foldedJson id layers)

        let reject =
            rejects
            |> List.map (fun (id, layers) ->
                JObj
                    [ "id", JStr id
                      "base", JStr(PageDocument.encode (decodeDoc basePage))
                      "layers", JStr(PageLayers.encode (decodeLayers layers))
                      "expected", PageLayers.refusalJson (refused layers) ])

        let file =
            JObj
                [ "version", JInt 1
                  "description", JStr description
                  "accept", JArr accept
                  "conflict", JArr conflict
                  "reject", JArr reject ]

        Canonical.write Rendering.CrossHost file + "\n"

    let regenerating = Environment.GetEnvironmentVariable "FUARAN_REGEN" = "1"

    let manifest =
        Canonical.write
            Rendering.CrossHost
            (JObj
                [ "version", JInt 1
                  "description",
                  JStr
                      "The page layers fold (WIRE_FORMAT.md 36, Phase 2551). SELF-ENUMERATED, so the directory is one corpus family (27.7): `page-layers`. page-layers-vectors.json carries folds that are accepted with their folded documents, folds that hold conflicting ops with the conflicts they report, and folds that are refused with the refusal. A host that folds page layers runs every vector through its own layers codec and fold and compares byte for byte; a host that folds none declares the family not applicable (36.7). Emitted by the reference host (fuaran-dotnet, FUARAN_REGEN=1 over Fuaran.UI.Tests)."
                  "files", JArr [ JStr FileName ] ])
        + "\n"

// ─── tests ───────────────────────────────────────────────────────────────────

[<Tests>]
let codecTests =
    testList
        "Phase 2551 - the layers codec"
        [ test "a canonical layers document re-encodes byte-identically" {
              let canonical = PageLayers.encode (decodeLayers threeLayers)
              Expect.equal (PageLayers.encode (decodeLayers canonical)) canonical "round trip"
          }

          test "the layers decode in order, each op its case" {
              match decodeLayers threeLayers with
              | [ p; t; i ] ->
                  Expect.equal
                      [ p.Name; t.Name; i.Name ]
                      [ "platform"; "team"; "individual" ]
                      "the layers in document order"

                  Expect.equal
                      [ p.Principal; t.Principal; i.Principal ]
                      [ PrincipalKind.Platform; PrincipalKind.Team; PrincipalKind.Individual ]
                      "the principals"

                  match t.Ops with
                  | [ LayerOp.SetRequest("orders-today", r); LayerOp.Tree _; LayerOp.Tree _ ] ->
                      Expect.equal r.Kind "presentation" "the request's kind"
                  | other -> failwithf "the team layer's ops: %A" other

                  match i.Ops with
                  | [ LayerOp.SetParameterDefault("range", JStr "7"); LayerOp.Tree _ ] -> ()
                  | other -> failwithf "the individual layer's ops: %A" other
              | other -> failwithf "three layers expected, got %d" other.Length
          }

          test "an undeclared member, an unknown op and another kind are refused at their path" {
              let refusal (json: string) =
                  match PageLayers.decode json with
                  | Ok _ -> failwithf "accepted: %s" json
                  | Error e -> DecodeError.codeName e.Code, DecodePath.render e.Path

              Expect.equal
                  (refusal (layersOf [ """{"name":"t","ops":[],"principal":"team","extra":1}""" ]))
                  ("UndeclaredMember", "$[\"layers\"][0][\"extra\"]")
                  "an undeclared layer member"

              Expect.equal
                  (refusal (layersOf [ layer "t" "team" [ """{"$type":"Rename","key":"a"}""" ] ]))
                  ("UnknownTag", "$[\"layers\"][0][\"ops\"][0][\"$type\"]")
                  "an op outside the four"

              Expect.equal
                  (refusal (layersOf [ layer "t" "owner" [] ]))
                  ("UnknownTag", "$[\"layers\"][0][\"principal\"]")
                  "a principal outside the three"

              Expect.equal
                  (refusal """{"kind":"pageDocument","layers":[],"version":1}""")
                  ("UnknownTag", "$[\"kind\"]")
                  "a document of another kind"
          }

          test "a layer's head is SHA-256 over its canonical ops array" {
              let l = decodeLayers threeLayers |> List.head

              let ops =
                  """[{"$type":"Tree","op":{"$type":"UpdateProp","path":"Label","target":"revenue-today","value":"Revenue so far today"}}]"""

              Expect.equal (PageLayers.head l) ("sha256:" + Hash.sha256Hex ops) "the head"
          } ]

[<Tests>]
let foldTests =
    testList
        "Phase 2551 - the fold"
        [ test "three layers fold in order to the page each states" {
              let f = folded threeLayers
              let doc = f.Document

              Expect.isEmpty f.Conflicts "nothing held"
              Expect.equal (ids doc.Tree) [ "range"; "overview"; "detail" ] "the page's sections"

              Expect.equal
                  (find "overview" doc.Tree |> Option.map ids)
                  (Some [ "orders-today"; "revenue-today"; "revenue-trend" ])
                  "the team's insert and move, in the individual's order"

              Expect.equal (find "detail" doc.Tree |> Option.map ids) (Some []) "the trend left the detail section"

              Expect.stringContains
                  (nodeJson doc "revenue-today")
                  "\"label\":\"Revenue so far today\""
                  "the platform's retitle"

              Expect.stringContains
                  (nodeJson doc "range")
                  "{\"$type\":\"State\",\"defaultValue\":\"7\",\"key\":\"range\"}"
                  "the individual's range default"

              Expect.equal
                  (doc.Requests |> Map.toList |> List.map fst)
                  [ "orders-today"; "revenue-by-store"; "revenue-today" ]
                  "the team's request beside the seed's"

              let layers = decodeLayers threeLayers

              Expect.equal
                  doc.Provenance.OpsHeads
                  (layers |> List.map (fun l -> l.Name, PageLayers.head l) |> Map.ofList)
                  "each layer's head, by name"

              Expect.equal doc.Provenance.Author "platform-admin" "the base's author: the fold names none"
          }

          test "the fold is deterministic: the same inputs fold to the same bytes" {
              let once = PageDocument.encode (folded threeLayers).Document
              let again = PageDocument.encode (folded threeLayers).Document
              Expect.equal again once "two folds"
              Expect.equal (PageDocument.encode (decodeDoc once)) once "the folded document is canonical"
          }

          test "no layers fold to the base" {
              let doc = decodeDoc basePage

              match PageDocument.foldLayers [] doc with
              | Ok f ->
                  Expect.equal (PageDocument.encode f.Document) (PageDocument.encode doc) "the base"
                  Expect.isEmpty f.Conflicts "nothing held"
              | Error r -> failwithf "refused: %A" r
          } ]

[<Tests>]
let conflictTests =
    let conflictsOf (id: string) =
        (folded (conflicts |> List.find (fst >> (=) id) |> snd)).Conflicts

    testList
        "Phase 2551 - each conflict names both layers and the node or key"
        [ test "two layers moving one node: the later move is held" {
              let layers = conflicts |> List.find (fst >> (=) "moved-twice") |> snd
              let f = folded layers

              Expect.equal
                  f.Conflicts
                  [ LayerConflict.MovedTwice("revenue-trend", "individual", "team") ]
                  "the conflict"

              Expect.equal
                  (find "overview" f.Document.Tree |> Option.map ids)
                  (Some [ "revenue-today"; "revenue-trend" ])
                  "the team's move stands: never last-writer-wins"
          }

          test "an op on a node an earlier layer removed is held, not dropped silently" {
              Expect.equal
                  (conflictsOf "node-removed")
                  [ LayerConflict.NodeRemoved("revenue-today", "individual", "team") ]
                  "the conflict"
          }

          test "removing a request an earlier layer removed is held with its node's removal" {
              Expect.equal
                  (conflictsOf "request-removed")
                  [ LayerConflict.NodeRemoved("revenue-today", "individual", "team")
                    LayerConflict.RequestRemoved("revenue-today", "individual", "team") ]
                  "both conflicts, in fold order"
          }

          test "removing a request a node still names is held, naming the node and who placed it" {
              Expect.equal
                  (conflictsOf "request-still-named-by-the-base")
                  [ LayerConflict.RequestStillNamed("revenue-today", "revenue-today", "individual", None) ]
                  "placed by the base"

              Expect.equal
                  (conflictsOf "request-still-named-by-a-layer")
                  [ LayerConflict.RequestStillNamed("orders-today", "orders-today", "individual", Some "team") ]
                  "placed by the team"
          }

          test "a later layer re-stating an earlier layer's value is not a conflict" {
              let layers =
                  layersOf
                      [ layer "team" "team" [ updateLabel "revenue-today" "Team's" ]
                        layer "individual" "individual" [ updateLabel "revenue-today" "Mine" ] ]

              let f = folded layers
              Expect.isEmpty f.Conflicts "nothing held"
              Expect.stringContains (nodeJson f.Document "revenue-today") "\"label\":\"Mine\"" "the individual's title"
          } ]

[<Tests>]
let refusalTests =
    let refusalOf (id: string) =
        refused (rejects |> List.find (fst >> (=) id) |> snd)

    testList
        "Phase 2551 - each refusal names its layer"
        [ test "a layer giving a data-bearing node inline rows is refused by the page rules" {
              match refusalOf "inline-rows" with
              | FoldRefusal.PageRulesBroken(Some "individual", defects) ->
                  let codes =
                      defects
                      |> List.map (fun d -> let code, _, _ = PreEmitValidate.describe d in code)

                  Expect.contains codes "FUARAN167" "no inline rows"
              | other -> failwithf "refused otherwise: %A" other
          }

          test "a request no node names after the layer is refused by the binding rule" {
              match refusalOf "request-no-node-names" with
              | FoldRefusal.Invalid(Some "team", PageRefusal.Unbound [ PageDocumentDefect.UnnamedRequest "orphan" ]) ->
                  ()
              | other -> failwithf "refused otherwise: %A" other
          }

          test "an op its own layer cannot apply is refused with the apply code" {
              match refusalOf "op-on-no-node" with
              | FoldRefusal.OpRefused("platform", 0, "NodeNotFound", _) -> ()
              | other -> failwithf "refused otherwise: %A" other
          }

          test "a parameter default no binding reads is refused" {
              match refusalOf "parameter-no-binding-reads" with
              | FoldRefusal.OpRefused("team", 0, "ParameterNotFound", _) -> ()
              | other -> failwithf "refused otherwise: %A" other
          }

          test "layers out of principal order, or named twice, are refused before any op" {
              Expect.equal
                  (refusalOf "out-of-order")
                  (FoldRefusal.LayerOutOfOrder("platform", PrincipalKind.Platform, PrincipalKind.Team))
                  "platform after team"

              Expect.equal (refusalOf "layer-named-twice") (FoldRefusal.InvalidLayerName "team") "two teams"
          } ]

[<Tests>]
let corpusTests =
    testList
        "Phase 2551 - the page-layers corpus family"
        [ test "the committed family is what the reference computes" {
              match Fuaran.Tests.CorpusRoot.tryFind () with
              | None -> () // a single-repo checkout: no corpus to compare against
              | Some root ->
                  let dir = Path.Combine(root, Vectors.FamilyDir)
                  let path = Path.Combine(dir, Vectors.FileName)
                  let manifestPath = Path.Combine(dir, "manifest.json")
                  let emitted = Vectors.emit ()

                  if Vectors.regenerating then
                      Directory.CreateDirectory dir |> ignore
                      File.WriteAllText(path, emitted)
                      File.WriteAllText(manifestPath, Vectors.manifest)
                  else
                      Expect.isTrue (File.Exists path) (sprintf "the corpus at %s holds no %s" root path)
                      Expect.equal (File.ReadAllText path) emitted "regenerate with FUARAN_REGEN=1"
                      Expect.equal (File.ReadAllText manifestPath) Vectors.manifest "the family manifest"
          } ]
