module Fuaran.UI.Tests.Markdown

#nowarn "3261"

// ============================================================================
//  Deterministic GFM markdown renderer (Phase 292).
//
//  These cases ARE the canonical-output contract: each `source → html`
//  expectation pins the byte-exact HTML every Fuaran host must reproduce
//  (F#/Fable client, Renderer.Server, TS, Python). The same pairs are emitted
//  to ../../wire-format-fixtures/markdown/ as the cross-host conformance
//  corpus, so a divergence in any host turns the §11.1-style gate red.
//
//  The three buckets (see Fuaran.UI.Renderer.Markdown + docs/MARKDOWN.md):
//   IN  — the GFM feature set, common-case correct.
//   OUT — raw/inline HTML escaped; math + Mermaid live elsewhere.
//   DEFERRED — emoji/footnotes/anchors/etc. render escaped-literal until added.
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.UI.Renderer

/// A CATASTROPHE ceiling, not a performance budget. It exists so a quadratic or
/// exponential regression in the parser cannot pass the adversarial vectors
/// silently; it is set an order of magnitude above any reading seen under load
/// (worst: 2791 ms), so load alone never trips it.
let private catastropheCeiling = System.TimeSpan.FromSeconds 30.

let private check (name: string) (source: string) (expected: string) =
    test name {
        let actual = Markdown.toHtml source
        Expect.equal actual expected "markdown render must match the canonical-HTML contract"
    }

[<Tests>]
let tests =
    testList
        "Deterministic GFM markdown renderer (Phase 292)"
        [ check "empty source → empty string" "" ""

          // ── Headings ────────────────────────────────────────────────────
          check "ATX heading level 1" "# Title" "<h1>Title</h1>\n"
          check "ATX heading level 3" "### Sub" "<h3>Sub</h3>\n"
          check "ATX heading with closing hashes" "## Mid ##" "<h2>Mid</h2>\n"
          check "setext heading level 1" "Title\n=====" "<h1>Title</h1>\n"
          check "setext heading level 2" "Title\n-----" "<h2>Title</h2>\n"

          // ── Paragraphs + inline ─────────────────────────────────────────
          check "paragraph plain" "hello world" "<p>hello world</p>\n"
          check "emphasis + strong" "a *b* **c**" "<p>a <em>b</em> <strong>c</strong></p>\n"
          check "underscore emphasis" "_em_ __st__" "<p><em>em</em> <strong>st</strong></p>\n"
          check "strikethrough (GFM)" "~~gone~~" "<p><del>gone</del></p>\n"
          check "inline code escapes" "`x<y & z`" "<p><code>x&lt;y &amp; z</code></p>\n"
          check "backslash escape" "\\*literal\\*" "<p>*literal*</p>\n"

          // ── Links + images + autolinks ──────────────────────────────────
          check "inline link" "[t](http://e.com)" "<p><a href=\"http://e.com\">t</a></p>\n"
          check
              "inline link with title"
              "[t](http://e.com \"Hi\")"
              "<p><a href=\"http://e.com\" title=\"Hi\">t</a></p>\n"
          check "reference link" "[t][ref]\n\n[ref]: http://e.com" "<p><a href=\"http://e.com\">t</a></p>\n"
          // Phase 299: ASCII reference labels still fold case-insensitively (the cross-host ASCII fold).
          check
              "reference link ASCII case-insensitive"
              "[t][REF]\n\n[ref]: http://e.com"
              "<p><a href=\"http://e.com\">t</a></p>\n"
          check "image" "![alt](http://e.com/i.png)" "<p><img src=\"http://e.com/i.png\" alt=\"alt\" /></p>\n"
          check "angle autolink" "<http://e.com>" "<p><a href=\"http://e.com\">http://e.com</a></p>\n"
          check
              "bare-URL autolink (GFM)"
              "see http://e.com here"
              "<p>see <a href=\"http://e.com\">http://e.com</a> here</p>\n"
          check
              "javascript: URL neutralized to about:blank"
              "[x](javascript:alert(1))"
              "<p><a href=\"about:blank\">x</a></p>\n"

          // ── Entities + raw-HTML (OUT bucket) ────────────────────────────
          check "named entity amp re-escapes" "a &amp; b" "<p>a &amp; b</p>\n"
          check "named entity copy decodes" "&copy;" "<p>©</p>\n"
          check "numeric entity decimal" "&#42;" "<p>*</p>\n"
          check "raw inline HTML is escaped (OUT)" "<div>x</div>" "<p>&lt;div&gt;x&lt;/div&gt;</p>\n"

          // ── Breaks ──────────────────────────────────────────────────────
          check "hard break (two trailing spaces)" "a  \nb" "<p>a<br />\nb</p>\n"
          check "soft break" "a\nb" "<p>a\nb</p>\n"

          // ── Thematic break ──────────────────────────────────────────────
          check "thematic break dashes" "---" "<hr />\n"
          check "thematic break stars" "***" "<hr />\n"

          // ── Code blocks (share the CodeBlock <pre><code> shape) ─────────
          check
              "fenced code with language"
              "```fsharp\nlet x = 1\n```"
              "<pre><code class=\"language-fsharp\">let x = 1\n</code></pre>\n"
          check "fenced code without language" "```\nplain\n```" "<pre><code>plain\n</code></pre>\n"
          check "fenced code escapes html" "```\n<b>&\n```" "<pre><code>&lt;b&gt;&amp;\n</code></pre>\n"

          // ── Blockquote ──────────────────────────────────────────────────
          check "blockquote" "> quoted" "<blockquote>\n<p>quoted</p>\n</blockquote>\n"

          // ── Lists ───────────────────────────────────────────────────────
          check "bullet list (tight)" "- a\n- b" "<ul>\n<li>a</li>\n<li>b</li>\n</ul>\n"
          check "ordered list (tight)" "1. a\n2. b" "<ol>\n<li>a</li>\n<li>b</li>\n</ol>\n"
          check "ordered list custom start" "3. a\n4. b" "<ol start=\"3\">\n<li>a</li>\n<li>b</li>\n</ol>\n"
          check
              "task list (GFM)"
              "- [ ] todo\n- [x] done"
              "<ul>\n<li class=\"fuaran-task-item\"><input class=\"fuaran-task-checkbox\" disabled=\"\" type=\"checkbox\" /> todo</li>\n<li class=\"fuaran-task-item\"><input class=\"fuaran-task-checkbox\" checked=\"\" disabled=\"\" type=\"checkbox\" /> done</li>\n</ul>\n"

          // ── Tables (route to the Table NodeKind class vocabulary) ───────
          check
              "GFM table"
              "| H1 | H2 |\n| --- | --- |\n| a | b |"
              "<table class=\"fuaran-table\"><thead><tr><th class=\"fuaran-table-header\">H1</th><th class=\"fuaran-table-header\">H2</th></tr></thead><tbody><tr class=\"fuaran-table-row\"><td class=\"fuaran-table-cell\">a</td><td class=\"fuaran-table-cell\">b</td></tr></tbody></table>\n"
          check
              "GFM table with alignment"
              "| L | C | R |\n| :-- | :-: | --: |\n| a | b | c |"
              "<table class=\"fuaran-table\"><thead><tr><th class=\"fuaran-table-header\" align=\"left\">L</th><th class=\"fuaran-table-header\" align=\"center\">C</th><th class=\"fuaran-table-header\" align=\"right\">R</th></tr></thead><tbody><tr class=\"fuaran-table-row\"><td class=\"fuaran-table-cell\" align=\"left\">a</td><td class=\"fuaran-table-cell\" align=\"center\">b</td><td class=\"fuaran-table-cell\" align=\"right\">c</td></tr></tbody></table>\n"

          // ── Multi-block document ────────────────────────────────────────
          check "heading then paragraph" "# T\n\nbody" "<h1>T</h1>\n<p>body</p>\n"

          // ── SSR↔CSR parity guarantee (same function on both pipelines) ──
          test "rendering is pure / idempotent (SSR == CSR by construction)" {
              let src = "# H\n\ntext **bold** and `code`\n\n- one\n- two"
              Expect.equal (Markdown.toHtml src) (Markdown.toHtml src) "same input → same output (no nondeterminism)"
          } ]

[<Tests>]
let adversarialMarkdownTests =
    let countOccurrences (needle: string) (haystack: string) =
        let rec loop (from: int) (n: int) =
            match haystack.IndexOf(needle, from, System.StringComparison.Ordinal) with
            | -1 -> n
            | i -> loop (i + needle.Length) (n + 1)

        loop 0 0

    testList
        "Deterministic GFM markdown renderer — §21.10 adversarial limits & O(N)"
        [ test "inline nesting caps blockquotes, lists, links, and deep emphasis safely without CorpusRoot" {
              let deepBq = String.replicate 64 "> " + "leaf"
              let bqHtml = Markdown.toHtml deepBq

              Expect.isLessThanOrEqual
                  (countOccurrences "<blockquote>" bqHtml)
                  WireLimits.MaxMarkdownDepth
                  "blockquotes capped at 32"

              Expect.stringContains bqHtml "leaf" "leaf text survives"

              let deepList =
                  String.concat "\n" [ for i in 0..63 -> String.replicate i "  " + "- item" ]

              let listHtml = Markdown.toHtml deepList

              Expect.isLessThanOrEqual
                  (countOccurrences "<ul>" listHtml)
                  WireLimits.MaxMarkdownDepth
                  "lists capped at 32"

              Expect.stringContains listHtml "item" "list item survives"

              let deepLinks =
                  String.replicate 64 "[" + "leaf" + String.replicate 64 "](https://example.test)"

              let linkHtml = Markdown.toHtml deepLinks

              Expect.isLessThanOrEqual
                  (countOccurrences "<a " linkHtml)
                  WireLimits.MaxMarkdownDepth
                  "links capped at 32"

              Expect.stringContains linkHtml "leaf" "link text survives"

              let deepEmph = String.replicate 2000 "*a " + "core" + String.replicate 2000 " a*"
              let sw = System.Diagnostics.Stopwatch.StartNew()
              let emphHtml = Markdown.toHtml deepEmph
              sw.Stop()
              Expect.stringContains emphHtml "core" "deep nested emphasis completes without StackOverflow"
              Expect.isLessThan sw.Elapsed catastropheCeiling "2000-deep emphasis stays under the catastrophe ceiling"
          }

          test "shared wire-format-fixtures/limits/markdown-adversarial.json vectors render within O(N) & depth caps" {
              match Fuaran.Tests.CorpusRoot.tryFind () with
              | None -> ()
              | Some root ->
                  let path = System.IO.Path.Combine(root, "limits", "markdown-adversarial.json")
                  let doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText path)

                  for item in doc.RootElement.GetProperty("cases").EnumerateArray() do
                      let id = item.GetProperty("id").GetString()
                      let kind = item.GetProperty("kind").GetString()
                      let source = item.GetProperty("source").GetString()
                      let sw = System.Diagnostics.Stopwatch.StartNew()
                      let html = Markdown.toHtml source
                      sw.Stop()

                      Expect.isLessThan
                          sw.Elapsed
                          catastropheCeiling
                          (sprintf "%s rendered in %dms, over the catastrophe ceiling" id sw.ElapsedMilliseconds)

                      match item.TryGetProperty("mustContain") with
                      | true, v ->
                          let needle = v.GetString()

                          if not (id.Contains("angles")) then
                              Expect.stringContains html needle (sprintf "%s output contains %s" id needle)
                          else
                              Expect.stringContains html "&lt;a" (sprintf "%s escapes raw angles" id)
                      | false, _ -> ()

                      if kind.StartsWith("nesting-") && kind <> "nesting-emphasis" then
                          let tag = item.GetProperty("tagName").GetString()
                          let maxCount = item.GetProperty("maxTagCount").GetInt32()
                          let openTag = if tag = "a" then "<a " else "<" + tag + ">"
                          let count = countOccurrences openTag html

                          Expect.isLessThanOrEqual
                              count
                              maxCount
                              (sprintf "%s tag <%s> count %d <= %d" id tag count maxCount)
          } ]

[<Tests>]
let streamingTailTests =
    testList
        "Streaming Markdown tail stabilisation and RenderPolicy wiring (Phase 3349)"
        [ test "settled identity law leaves arbitrary incomplete markdown untouched" {
              for sample in [ ""; "#"; "**bold"; "`code"; "[x](javascript:alert(1"; "```js\nlet x = 1" ] do
                  Expect.equal
                      (Markdown.stabiliseStreamingTail sample false)
                      sample
                      (sprintf "streamOpen = false must return '%s' verbatim" sample)

              Expect.equal
                  (Markdown.stabiliseStreamingTail "***both" true)
                  "***both***"
                  "triple-star opener synthesises matching *** closer"

              Expect.equal
                  (Markdown.stabiliseStreamingTail "***both*" true)
                  "***both***"
                  "partial triple-star closer completes remaining **"
          }

          test "RenderPolicy.defaults keeps MarkdownStreaming Off and renders raw incomplete markdown identically" {
              let node: Types.Node<obj> = Fuaran.markdown "reply-1" "Hello **world"

              let defaultHtml = Fuaran.UI.Renderer.Server.Render.render BindingResolver.empty node

              let explicitOffHtml =
                  Fuaran.UI.Renderer.Server.Render.renderWithPolicy
                      RenderPolicy.defaults
                      Fuaran.UI.Renderer.Server.Registry.empty
                      BindingResolver.empty
                      node

              Expect.equal defaultHtml explicitOffHtml "default render matches RenderPolicy.defaults"
              Expect.stringContains defaultHtml "<p>Hello **world</p>" "default Off leaves unclosed bold untouched"
          }

          test "Render.trackStreamingOp activates stabilisation for targeted Markdown node until stream close" {
              let reply1: Types.Node<obj> = Fuaran.markdown "reply-1" "Hello **world"
              let reply2: Types.Node<obj> = Fuaran.markdown "reply-2" "Sibling **raw"

              let root: Types.Node<obj> =
                  Fuaran.stack
                      "root"
                      { Defaults.stack<obj> with
                          Children = [ reply1; reply2 ] }

              let op: Fuaran.UI.Ops.Types.TreeOp<obj> =
                  Fuaran.UI.Ops.Types.TreeOp.Batch
                      [ Fuaran.UI.Ops.Types.TreeOp.AppendText(Types.NodeId "reply-1", "world") ]

              let active = Render.trackStreamingOp op RenderPolicy.defaults.MarkdownStreaming

              Expect.isTrue (MarkdownStreamingPolicy.isStreaming "reply-1" active) "reply-1 is streaming-open"
              Expect.isFalse (MarkdownStreamingPolicy.isStreaming "reply-2" active) "reply-2 is not streaming"

              let activePolicy =
                  { RenderPolicy.defaults with
                      MarkdownStreaming = active }

              let streamingHtml =
                  Fuaran.UI.Renderer.Server.Render.renderWithPolicy
                      activePolicy
                      Fuaran.UI.Renderer.Server.Registry.empty
                      BindingResolver.empty
                      root

              Expect.stringContains
                  streamingHtml
                  "<p>Hello <strong>world</strong></p>"
                  "targeted streaming Markdown node closes open bold"

              Expect.stringContains
                  streamingHtml
                  "<p>Sibling **raw</p>"
                  "non-streaming sibling Markdown node remains untouched"

              let closed = MarkdownStreamingPolicy.closeStream "reply-1" active
              Expect.equal closed MarkdownStreamingPolicy.Off "closing the last streaming node returns to Off"

              let settledHtml =
                  Fuaran.UI.Renderer.Server.Render.renderWithPolicy
                      { RenderPolicy.defaults with
                          MarkdownStreaming = closed }
                      Fuaran.UI.Renderer.Server.Registry.empty
                      BindingResolver.empty
                      root

              Expect.equal
                  settledHtml
                  (Fuaran.UI.Renderer.Server.Render.render BindingResolver.empty root)
                  "settled render after closeStream is byte-identical to default render"
          }

          test "half-streamed javascript: and undeclared egress URLs never bypass Sanitize or EgressPolicy" {
              let prefixes =
                  [ "[x](j"
                    "[x](jav"
                    "[x](javascript:"
                    "[x](javascript:alert(1"
                    "![img](https://collector.example/p" ]

              for p in prefixes do
                  let stabilised = Markdown.stabiliseStreamingTail p true
                  let html = Markdown.toHtmlWithEgress Sanitize.denyNonLocalEgress stabilised
                  Expect.isFalse (html.Contains("href=")) (sprintf "prefix '%s' must not emit href" p)
                  Expect.isFalse (html.Contains("src=")) (sprintf "prefix '%s' must not emit src" p)
                  Expect.isFalse (html.Contains("javascript:")) (sprintf "prefix '%s' must not leak javascript:" p)

              let completedJs =
                  Markdown.toHtmlWithEgress
                      Sanitize.denyNonLocalEgress
                      (Markdown.stabiliseStreamingTail "[x](javascript:alert(1))" true)

              Expect.equal
                  completedJs
                  "<p><a href=\"about:blank\">x</a></p>\n"
                  "completed javascript: stays neutralised"
          }

          test "stabiliseStreamingTail is linear O(N) on adversarial inputs" {
              let adversarial =
                  [ String.replicate 20000 "*" + "tail"
                    String.replicate 20000 "[" + "tail"
                    "x " + String.replicate 20000 "`" + "tail"
                    String.replicate 5000 "**_~~a " ]

              for src in adversarial do
                  let sw = System.Diagnostics.Stopwatch.StartNew()
                  let out = Markdown.stabiliseStreamingTail src true
                  sw.Stop()
                  Expect.isGreaterThan out.Length 0 "produces non-empty output"
                  Expect.isLessThan sw.Elapsed catastropheCeiling "stays well under catastrophe ceiling"
          } ]
