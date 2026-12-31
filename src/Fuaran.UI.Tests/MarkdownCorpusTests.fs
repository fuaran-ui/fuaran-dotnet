module Fuaran.UI.Tests.MarkdownCorpus

#nowarn "3261" // DirectoryInfo.Parent + JsonElement.GetString() are legitimately nullable here.

// ============================================================================
//  Cross-host markdown-render conformance gate — F# leg (Phase 292).
//
//  Reads the workspace-root corpus ../../wire-format-fixtures/markdown/corpus.json
//  and asserts the F# reference renderer (Fuaran.UI.Renderer.Markdown.toHtml)
//  reproduces every `source → html` pair byte-for-byte. This pins the corpus
//  to the F# renderer (Leg A: `F# == corpus`); the TS (@fuaran-ui/renderer) and
//  Python (fuaran_ui.renderer) hosts run the same corpus (Leg B: `TS == corpus`,
//  `Py == corpus`) — together proving `F# == TS == Py`, the §11.1-style
//  byte-parity gate applied to markdown rendering.
//
//  Skips gracefully when the corpus is absent (a standalone fuaran-dotnet/ checkout
//  without the workspace sibling) — the inline MarkdownTests still pin the
//  contract in that case.
//
//  Phase 1032: a fixture may carry a `policy` naming the destination policy the
//  render is performed under (WIRE_FORMAT §14.1). The name is mapped to a policy
//  this host CONSTRUCTS — the corpus never carries one as data, because a policy
//  that can arrive as data is one a hostile emission can widen. An UNKNOWN name
//  fails rather than falling back: a silent fallback to the permissive policy
//  would turn a fixture the host cannot yet evaluate into one it appears to pass.
// ============================================================================

open System
open System.IO
open System.Text.Json
open Expecto
open Fuaran.UI.Renderer

let private tryFindCorpus () : string option =
    Fuaran.Tests.CorpusRoot.tryFind ()
    |> Option.map (fun r -> Path.Combine(r, "markdown", "corpus.json"))
    |> Option.filter File.Exists

[<Tests>]
let tests =
    match tryFindCorpus () with
    | None ->
        testList
            "Markdown render corpus (cross-host gate)"
            [ test "corpus absent — skipped (standalone checkout)" {
                  Expect.isTrue
                      true
                      "wire-format-fixtures/markdown/corpus.json not found; inline MarkdownTests still apply"
              } ]
    | Some path ->
        let doc = JsonDocument.Parse(File.ReadAllText path)

        /// The named policies of WIRE_FORMAT §14.1, CONSTRUCTED here.
        let policyByName (name: string) : Sanitize.EgressPolicy =
            match name with
            | "permissive" -> Sanitize.permissiveEgress
            | "denyNonLocal" -> Sanitize.denyNonLocalEgress
            | "declaredExample" ->
                Sanitize.denyNonLocalEgress
                |> Sanitize.allowOrigin (Sanitize.ExactHost "cdn.example") [ Sanitize.EgressClass.Media ]
                |> Sanitize.allowOrigin (Sanitize.HostSuffix "docs.example") [ Sanitize.EgressClass.Hyperlink ]
            | other -> failwithf "markdown corpus names a policy this host does not construct: '%s'" other

        let policyName (el: JsonElement) =
            match el.TryGetProperty "policy" with
            | true, v -> v.GetString()
            | _ -> "permissive"

        // Phase 2591 — a fixture may declare the `citations` its text cites, in their wire form.
        // A label is already a literal here: the corpus pins the render, not the resolver.
        let citationsOf (el: JsonElement) : Markdown.Citation list =
            match el.TryGetProperty "citations" with
            | true, v ->
                [ for c in v.EnumerateArray() ->
                      { Name = c.GetProperty("name").GetString()
                        Reference = c.GetProperty("reference").GetString()
                        Label =
                          match c.TryGetProperty "label" with
                          | true, l -> Some(l.GetString())
                          | _ -> None } ]
            | _ -> []

        let cases =
            [ for el in doc.RootElement.GetProperty("fixtures").EnumerateArray() ->
                  el.GetProperty("id").GetString(),
                  policyName el,
                  el.GetProperty("source").GetString(),
                  el.GetProperty("html").GetString(),
                  citationsOf el ]

        testList
            "Markdown render corpus (cross-host gate)"
            [ test "corpus is non-empty" {
                  Expect.isGreaterThan (List.length cases) 0 "corpus.json must contain fixtures"
              }

              test "the corpus exercises the destination policy" {
                  // A guard on the CORPUS rather than the renderer: without a
                  // policied fixture every assertion below runs on the permissive
                  // path, and the gate would be green on a host that never
                  // implemented §14.1 at all.
                  let policied =
                      cases |> List.filter (fun (_, p, _, _, _) -> p <> "permissive") |> List.length

                  Expect.isGreaterThan policied 0 "corpus.json must carry policied fixtures (WIRE_FORMAT §14.1)"
              }

              for (id, policy, source, html, citations) in cases do
                  test (sprintf "%s — F# render is byte-identical to the corpus" id) {
                      Expect.equal
                          (Markdown.toHtmlCited (policyByName policy) citations source)
                          html
                          "renderer must reproduce the canonical corpus HTML"
                  }

              for (id, policy, source, html, citations) in cases do
                  if policy = "permissive" && List.isEmpty citations then
                      test (sprintf "%s — the pure toHtml IS the permissive case" id) {
                          Expect.equal
                              (Markdown.toHtml source)
                              html
                              "toHtml must equal toHtmlWithEgress permissiveEgress, byte-for-byte"
                      } ]

let private tryFindStreamingCorpus () : string option =
    Fuaran.Tests.CorpusRoot.tryFind ()
    |> Option.map (fun r -> Path.Combine(r, "markdown-streaming", "manifest.json"))
    |> Option.filter File.Exists

[<Tests>]
let streamingCorpusTests =
    match tryFindStreamingCorpus () with
    | None ->
        testList
            "Markdown streaming-tail corpus (WIRE_FORMAT §14.2, Phase 3349)"
            [ test "streaming corpus absent — skipped (standalone checkout)" {
                  Expect.isTrue
                      true
                      "wire-format-fixtures/markdown-streaming/manifest.json not found; inline MarkdownTests still apply"
              } ]
    | Some path ->
        let doc = JsonDocument.Parse(File.ReadAllText path)

        let policyByName (name: string) : Sanitize.EgressPolicy =
            match name with
            | "permissive" -> Sanitize.permissiveEgress
            | "denyNonLocal" -> Sanitize.denyNonLocalEgress
            | "declaredExample" ->
                Sanitize.denyNonLocalEgress
                |> Sanitize.allowOrigin (Sanitize.ExactHost "cdn.example") [ Sanitize.EgressClass.Media ]
                |> Sanitize.allowOrigin (Sanitize.HostSuffix "docs.example") [ Sanitize.EgressClass.Hyperlink ]
            | other -> failwithf "markdown-streaming corpus names an unknown policy: '%s'" other

        let fixtures =
            [ for el in doc.RootElement.GetProperty("fixtures").EnumerateArray() ->
                  el.GetProperty("id").GetString(),
                  el.GetProperty("streamOpen").GetBoolean(),
                  el.GetProperty("policy").GetString(),
                  el.GetProperty("source").GetString(),
                  el.GetProperty("stabilised").GetString(),
                  el.GetProperty("html").GetString() ]

        testList
            "Markdown streaming-tail corpus (WIRE_FORMAT §14.2, Phase 3349)"
            [ test "streaming corpus is non-empty and covers open, settled, and policied vectors" {
                  Expect.isGreaterThan (List.length fixtures) 0 "manifest.json must contain fixtures"

                  let openCount = fixtures |> List.filter (fun (_, s, _, _, _, _) -> s) |> List.length

                  let settledCount =
                      fixtures |> List.filter (fun (_, s, _, _, _, _) -> not s) |> List.length

                  let policiedCount =
                      fixtures
                      |> List.filter (fun (_, _, p, _, _, _) -> p <> "permissive")
                      |> List.length

                  Expect.isGreaterThan openCount 0 "must include streamOpen = true fixtures"
                  Expect.isGreaterThan settledCount 0 "must include streamOpen = false identity fixtures"
                  Expect.isGreaterThan policiedCount 0 "must include non-permissive egress policy fixtures"
              }

              for (id, streamOpen, policy, source, expectedStabilised, expectedHtml) in fixtures do
                  test (sprintf "%s — F# stabiliseStreamingTail + HTML are byte-identical to corpus" id) {
                      let actualStabilised = Markdown.stabiliseStreamingTail source streamOpen

                      Expect.equal
                          actualStabilised
                          expectedStabilised
                          "stabiliseStreamingTail output must match corpus byte-for-byte"

                      let actualHtml = Markdown.toHtmlWithEgress (policyByName policy) actualStabilised

                      Expect.equal
                          actualHtml
                          expectedHtml
                          "rendered HTML over stabilised tail must match corpus byte-for-byte"

                      if not streamOpen then
                          Expect.equal actualStabilised source "settled identity law: streamOpen = false is verbatim"
                  } ]
