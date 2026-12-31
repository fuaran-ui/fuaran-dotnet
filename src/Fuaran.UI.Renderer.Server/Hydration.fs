module Fuaran.UI.Renderer.Server.Hydration

// ============================================================================
//  Fuaran — isomorphic hydration: server-side embedded-tree emission (Phase 143;
//  Phase 3064).
//
//  The "hydration-ready" emission mode: alongside the server-rendered HTML, embed
//  the canonical wire-format tree (and optionally seed state) as a
//  `<script type="application/json">` payload keyed to the render root's stable
//  id. The client `hydrate` mount reads that script, decodes it via
//  `Fuaran.UI.Ops.JsonDecode`, and attaches via React `hydrateRoot` against the
//  existing server DOM (instead of `createRoot` clobbering it) — server render
//  for first paint + SEO, hydrate for interactivity, one canonical tree across
//  both pipelines.
//
//  Script-injection safety: the embedded JSON has `<` / `>` / `&` replaced with
//  their `\uXXXX` escapes in a single `SearchValues<char>` + `ReadOnlySpan<char>`
//  slice pass so a `</script>` substring inside string data cannot break out of
//  the `<script>` element. JSON parsers read the escapes back to the original
//  characters, so the decoded tree is byte-identical to what the server encoded.
// ============================================================================

open System
open System.Buffers
open System.Text
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.OpStream.Abstractions

let private scriptEscapeChars: SearchValues<char> = SearchValues.Create("<>&")

/// The id of the embedded-tree `<script>` element for a render root, derived
/// from the root node's stable id. The client `hydrate` mount looks the tree up
/// by this id.
let scriptId (rootId: string) : string = sprintf "fuaran-hydrate-%s" rootId

let internal appendEscapedForScript (sb: StringBuilder) (json: string) : unit =
    if isNull json || json.Length = 0 then
        ()
    else
        let mutable span = json.AsSpan()
        let mutable idx = span.IndexOfAny(scriptEscapeChars)

        if idx < 0 then
            sb.Append(json) |> ignore
        else
            while idx >= 0 do
                if idx > 0 then
                    sb.Append(span.Slice(0, idx)) |> ignore

                let esc =
                    match span[idx] with
                    | '<' -> "\\u003c"
                    | '>' -> "\\u003e"
                    | _ -> "\\u0026"

                sb.Append(esc) |> ignore
                span <- span.Slice(idx + 1)
                idx <- span.IndexOfAny(scriptEscapeChars)

            if not span.IsEmpty then
                sb.Append(span) |> ignore

/// Escape a JSON string for safe embedding inside a `<script>` element. JSON
/// parsers decode `<` etc. back to the original characters, so the wire
/// tree round-trips unchanged. Public so every `<script>`-embedded JSON on the
/// server path (the document shell's JSON-LD among them) shares this one
/// definition rather than a copy.
let escapeForScript (json: string) : string =
    if isNull json then
        null
    elif json.Length = 0 then
        ""
    else
        let span = json.AsSpan()

        if span.IndexOfAny(scriptEscapeChars) < 0 then
            json
        else
            let sb = StringBuilder(json.Length + 16)
            appendEscapedForScript sb json
            sb.ToString()

let private appendEmbeddedTreeScript (sb: StringBuilder) (node: Node<obj>) : unit =
    let rootId = node.Id
    let rawJson = CanonicalJson.encodeNode node
    sb.EnsureCapacity(sb.Length + rawJson.Length + 128) |> ignore
    sb.Append("<script type=\"application/json\" id=\"") |> ignore
    MarkupWriter.appendEscaped sb (scriptId rootId)
    sb.Append("\" data-fuaran-hydrate-root=\"") |> ignore
    MarkupWriter.appendEscaped sb rootId
    sb.Append("\">") |> ignore
    appendEscapedForScript sb rawJson
    sb.Append("</script>") |> ignore

/// The embedded-tree `<script type="application/json">` element carrying the
/// canonical wire-format JSON, keyed to the render root's stable id.
let embeddedTreeElement (node: Node<obj>) : Markup =
    let rootId = node.Id
    let json = CanonicalJson.encodeNode node |> escapeForScript

    Markup.rawElement
        "script"
        [ "type", "application/json"
          "id", scriptId rootId
          "data-fuaran-hydrate-root", rootId ]
        json

/// Render a **hydration-ready** HTML string: the body-fragment HTML plus the
/// embedded wire-format tree as a `<script type="application/json">` payload the
/// client `hydrate` mount decodes (`JsonDecode.decodeNode`) and attaches via
/// React `hydrateRoot`. The host places this where it wants the hydratable
/// surface; the document shell + reference CSS stay host-owned.
let renderHydratable (sources: BindingResolver.BindingSources) (node: Node<obj>) : string =
    let sb = StringBuilder(4096)
    Render.renderInto sb (Render.mkContext sources node) node
    appendEmbeddedTreeScript sb node
    sb.ToString()

// ─── Islands (partial hydration, Phase 163) ─────────────────────────────────

/// The id of an island's embedded hydrate `<script>` (distinct from the
/// whole-tree `scriptId`, so islands and a whole-tree payload can coexist).
let islandScriptId (islandId: string) : string =
    sprintf "fuaran-hydrate-island-%s" islandId

let private childrenOf (node: Node<obj>) : Node<obj> list =
    Fuaran.UI.NodeChildren.children Fuaran.UI.NodeChildren.Reach.kindHeld node

let rec private collectIslandsInto (acc: ResizeArray<string * Node<obj>>) (node: Node<obj>) : unit =
    match Fuaran.UI.Node.islandId node with
    | Some id -> acc.Add(id, node)
    | None -> ()

    for child in childrenOf node do
        collectIslandsInto acc child

let private appendIslandScripts (sb: StringBuilder) (node: Node<obj>) : unit =
    let islands = ResizeArray<string * Node<obj>>()
    collectIslandsInto islands node

    for i = 0 to islands.Count - 1 do
        let islandId, islandNode = islands[i]
        let rawJson = CanonicalJson.encodeNode (Fuaran.UI.Node.stripIsland islandNode)
        sb.EnsureCapacity(sb.Length + rawJson.Length + 128) |> ignore
        sb.Append("<script type=\"application/json\" id=\"") |> ignore
        MarkupWriter.appendEscaped sb (islandScriptId islandId)
        sb.Append("\" data-fuaran-island-payload=\"") |> ignore
        MarkupWriter.appendEscaped sb islandId
        sb.Append("\">") |> ignore
        appendEscapedForScript sb rawJson
        sb.Append("</script>") |> ignore

/// Render the page statically with per-island boundary markers (the renderer
/// wraps each `Node.asIsland` subtree in `<div data-fuaran-island>`) plus one
/// embedded hydrate `<script>` per island. A tree with zero islands returns
/// exactly `Render.render sources node` (no wrappers, no scripts).
let renderWithIslands (sources: BindingResolver.BindingSources) (node: Node<obj>) : string =
    let sb = StringBuilder(4096)
    Render.renderInto sb (Render.mkContext sources node) node
    appendIslandScripts sb node
    sb.ToString()

/// `renderWithIslands` under an EXPLICIT destination policy (Phase 1026).
let renderWithIslandsAndEgress
    (egressPolicy: Sanitize.EgressPolicy)
    (sources: BindingResolver.BindingSources)
    (node: Node<obj>)
    : string =
    let sb = StringBuilder(4096)
    Render.renderInto sb (Render.mkContextWithEgress egressPolicy Registry.empty sources node) node
    appendIslandScripts sb node
    sb.ToString()
