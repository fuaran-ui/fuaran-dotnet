module Fuaran.UI.Renderer.Server.Tests.CustomPlaceholderCorpusTests

// ============================================================================
//  Phase 2917 — the `custom-placeholder/` corpus family (WIRE_FORMAT.md 25.7).
//
//  The placeholder a server emits for a `Custom` node with no registered
//  renderer was described only in prose, so every other host pinned it by
//  copying this host's goldens into its own tests. The family makes the corpus
//  the authority: each vector is a canonical node and the bytes a host emits
//  for it — the node wrapper's kind class, and the placeholder element that is
//  the wrapper's first child.
//
//  This host is the family's producer. The vectors are computed from the
//  shared plans (`RenderParity.customPlaceholderAttributes` / `-Text`,
//  `Theme.kindClass`), and the emitter PROVES each one against the server's
//  own render before the file is written. `FUARAN_REGEN=1` writes the family;
//  otherwise the committed bytes must equal the emission, and every vector is
//  certified against this renderer.
//
//  The ids are the point: one vector carries upper case, `_` and characters
//  the class rule replaces, one a run of replaced characters, so a host that
//  lowercases, keeps `_` out or collapses runs gets a different class. One
//  (Phase 2947) carries characters above U+FFFF, so a host that replaces per
//  code point rather than per UTF-16 code unit writes one `-` where two belong.
// ============================================================================

open System
open System.IO
open Expecto
open Fuaran.Core
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Server

[<Literal>]
let Directory = "custom-placeholder"

[<Literal>]
let FileName = "custom-placeholder-vectors.json"

/// One vector, as a host reads it.
type Vector =
    {
        Id: string
        /// The node's canonical wire bytes.
        Node: string
        /// The node wrapper's class attribute starts with this.
        KindClass: string
        /// The node wrapper's first child, byte for byte.
        Placeholder: string
    }

/// (vector id, node id, moduleId, componentId, what the vector exercises).
let private authored =
    [ "plain", "cp-plain", "widgets", "gauge", "ids that need no sanitising"
      "sanitised",
      "cp-sanitised",
      "Deal_flow",
      "Quality Ring/v2",
      "upper case and `_` are kept; a space and `/` each become `-`"
      "run", "cp-run", "acme.ui", "Gantt  (beta)", "every replaced character is its own `-`: a run is not collapsed"
      // U+1F680 (an emoji) and U+20000 (a supplementary-plane CJK ideograph).
      "astral",
      "cp-astral",
      "Launch\U0001F680pad",
      "chart\U00020000v1",
      "a character above U+FFFF is two UTF-16 code units, so it becomes `--` (Phase 2947)" ]

let private nodeOf (nodeId: string) (moduleId: string) (componentId: string) : Node<obj> =
    Fuaran.custom nodeId moduleId componentId Map.empty None []

/// The markup inside a node's own wrapper, and that wrapper's class value.
let private splitAtWrapper (nodeId: string) (html: string) : string * string =
    let at = html.IndexOf($"data-fuaran-node-id=\"{nodeId}\"", StringComparison.Ordinal)

    if at < 0 then
        failwithf "no wrapper carrying the node address %s in: %s" nodeId html

    let start = html.LastIndexOf('<', at)
    let tag = html.Substring(start, html.IndexOf('>', start) - start + 1)
    let classAt = tag.IndexOf("class=\"", StringComparison.Ordinal)

    if classAt < 0 then
        failwithf "the wrapper of %s carries no class: %s" nodeId tag

    let from = classAt + "class=\"".Length
    let classValue = tag.Substring(from, tag.IndexOf('"', from) - from)
    classValue, html.Substring(start + tag.Length)

/// A vector is met when the wrapper's class starts with its kind class (as a
/// whole token list) and the wrapper's first child is its placeholder.
let met (vector: Vector) (html: string) (nodeId: string) : string list =
    let classValue, inside = splitAtWrapper nodeId html

    [ if
          not (
              classValue = vector.KindClass
              || classValue.StartsWith(vector.KindClass + " ", StringComparison.Ordinal)
          )
      then
          sprintf "%s: the wrapper class %s does not start with %s" vector.Id classValue vector.KindClass
      if not (inside.StartsWith(vector.Placeholder, StringComparison.Ordinal)) then
          sprintf "%s: the wrapper's first child is not the placeholder — got %s" vector.Id inside ]

let private render (node: Node<obj>) =
    Render.renderWith Registry.empty BindingResolver.empty node

/// The vectors as the reference computes them, each proven against its render.
let private computed () : Vector list =
    authored
    |> List.map (fun (id, nodeId, moduleId, componentId, _) ->
        let node = nodeOf nodeId moduleId componentId

        let vector =
            { Id = id
              Node = Generated.encodeNode node
              KindClass = Theme.kindClass node.Kind
              Placeholder =
                Markup.toHtml (
                    Markup.textElement
                        "div"
                        (RenderParity.customPlaceholderAttributes moduleId componentId)
                        (RenderParity.customPlaceholderText moduleId componentId)
                ) }

        match met vector (render node) nodeId with
        | [] -> vector
        | problems -> failwithf "the reference does not meet its own vector: %A" problems)

let private description =
    "The identity-only Custom placeholder (WIRE_FORMAT.md 25.7, Phase 2917). SELF-ENUMERATED, so the directory is one corpus family (27.7): `custom-placeholder`. Each vector is a Custom node with no registered renderer: `node` is its canonical wire bytes, `kindClass` the leading tokens of its node wrapper's class attribute, and `placeholder` the wrapper's first child, byte for byte. A host decodes `node`, renders it on its server path with no Custom renderer registered and no contract card, finds the element carrying `data-fuaran-node-id` equal to the node's id, and compares. The per-component class fragment is each id with every UTF-16 code unit outside [a-zA-Z0-9_-] replaced by `-`, so a character above U+FFFF becomes `--`, case kept and runs not collapsed; `data-fuaran-custom-module`, `data-fuaran-custom-component` and the text keep the raw ids. Emitted by the reference host (fuaran-dotnet, FUARAN_REGEN=1 over Fuaran.UI.Renderer.Server.Tests)."

/// The family file, as the reference emits it.
let emit () : string =
    let descriptions =
        authored |> List.map (fun (id, _, _, _, what) -> id, what) |> Map.ofList

    let file =
        JObj
            [ "version", JInt 1
              "description", JStr description
              "vectors",
              JArr(
                  computed ()
                  |> List.map (fun v ->
                      JObj
                          [ "id", JStr v.Id
                            "description", JStr descriptions.[v.Id]
                            "node", JStr v.Node
                            "kindClass", JStr v.KindClass
                            "placeholder", JStr v.Placeholder ])
              ) ]

    Canonical.write Rendering.CrossHost file + "\n"

/// The family's own manifest.
let manifest: string =
    Canonical.write
        Rendering.CrossHost
        (JObj
            [ "version", JInt 1
              "description", JStr description
              "files", JArr [ JStr FileName ] ])
    + "\n"

let private regenerating = Environment.GetEnvironmentVariable "FUARAN_REGEN" = "1"

let private familyDir () =
    match Fuaran.Tests.CorpusRoot.tryFind () with
    | Some root -> Path.Combine(root, Directory)
    | None -> skiptest Fuaran.Tests.CorpusRoot.AbsentSkipReason

/// The committed vectors, read as any host reads them.
let vectors () : Vector list =
    let path = Path.Combine(familyDir (), FileName)

    if not (File.Exists path) then
        failwithf "the corpus holds no %s" path

    use doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText path)

    [ for v in doc.RootElement.GetProperty("vectors").EnumerateArray() ->
          { Id = v.GetProperty("id").GetString()
            Node = v.GetProperty("node").GetString()
            KindClass = v.GetProperty("kindClass").GetString()
            Placeholder = v.GetProperty("placeholder").GetString() } ]

/// The committed vector of that id.
let vector (id: string) : Vector =
    match vectors () |> List.tryFind (fun v -> v.Id = id) with
    | Some v -> v
    | None -> failwithf "the custom-placeholder family holds no vector %s" id

[<Tests>]
let customPlaceholderCorpusTests =
    testList
        "the custom-placeholder corpus family (Phase 2917)"
        [ test "the family is the reference's emission" {
              let dir = familyDir ()
              let path = Path.Combine(dir, FileName)
              let manifestPath = Path.Combine(dir, "manifest.json")
              let emitted = emit ()

              if regenerating then
                  IO.Directory.CreateDirectory dir |> ignore
                  File.WriteAllText(path, emitted)
                  File.WriteAllText(manifestPath, manifest)
              else
                  Expect.isTrue (File.Exists path) (sprintf "the corpus holds no %s" path)
                  Expect.equal (File.ReadAllText path) emitted "regenerate with FUARAN_REGEN=1"
                  Expect.equal (File.ReadAllText manifestPath) manifest "the family manifest"
          }

          test "every vector: the decoded node renders the vector's bytes" {
              let all = vectors ()
              Expect.isNonEmpty all "the family holds vectors"

              for v in all do
                  let node =
                      match Fuaran.UI.Ops.JsonDecode.decodeNodeObj v.Node with
                      | Ok node -> node
                      | Error e -> failwithf "%s: the node does not decode: %A" v.Id e

                  Expect.isEmpty (met v (render node) node.Id) v.Id
          } ]
