module Fuaran.UI.Renderer.Server.Tests.ServerRenderTests

// ============================================================================
//  Server renderer (Phase 140) — HTML-string output assertions.
//
//  The server renderer emits an HTML string on plain .NET. Unlike the Feliz
//  client renderer (whose .NET-side ReactElement is opaque), the server output
//  IS a string, so these tests assert directly on the emitted HTML: the shared
//  class vocabulary, real anchors, real markdown from the shared deterministic
//  GFM renderer (Phase 292 retired the server-side Markdig) — not the degraded
//  <pre> — the Theme :root block, and the client-library SSR placeholders.
//  Class + ARIA parity with the Feliz renderer is locked separately by the
//  Phase 142 conformance corpus.
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.Core
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Server

let private contains (needle: string) (haystack: string) =
    haystack.Contains(needle, System.StringComparison.Ordinal)

/// A representative chrome tree: heading, card (with a link + markdown), a
/// summary-list of label-value rows, and a disclosure.
let private chromeTree: Node<obj> =
    let link: Node<obj> = Fuaran.link "lnk" "/about" "About us"
    let md: Node<obj> = Fuaran.markdown "md" "# Hello\n\nA **bold** world."

    let card: Node<obj> =
        Fuaran.card
            "card"
            { Defaults.card<obj> with
                Heading = Some(TextSource.Literal "Welcome")
                Children = [ link; md ] }

    let row: Node<obj> =
        Fuaran.labelValueRow
            "row1"
            { Defaults.labelValueRow with
                Label = TextSource.Literal "Revenue"
                Value = Binding.Static(Some 1234.0)
                Format = CellFormat.Number(Some 0, None) }

    let summary: Node<obj> =
        Fuaran.summaryList
            "sum"
            { Defaults.summaryList<obj> with
                Heading = Some(TextSource.Literal "Totals")
                Children = [ row ] }

    let disclosure: Node<obj> =
        Fuaran.disclosure
            "disc"
            { Defaults.disclosure<obj> with
                Heading = TextSource.Literal "Details"
                Open = Binding.Static(Some true)
                DefaultOpen = true
                Children = [ (Fuaran.markdown "dmd" "More info.": Node<obj>) ] }

    let heading: Node<obj> =
        Fuaran.heading
            "h1"
            { Defaults.heading with
                Level = 1
                Text = TextSource.Literal "Scale Mastery" }

    Fuaran.dashboard
        "root"
        { Defaults.dashboard<obj> with
            Children = [ heading; card; summary; disclosure ] }

let private html = Render.render BindingResolver.empty chromeTree

[<Tests>]
let serverRenderTests =
    testList
        "Fuaran.UI.Renderer.Server"
        [ test "renders valid body-fragment HTML for a representative chrome tree" {
              Expect.isTrue (contains "fuaran-box-section" html) "section box role present"
              Expect.isTrue (contains "data-fuaran-node-id=\"root\"" html) "addressable node-id marker present"
              Expect.isTrue (contains "fuaran-surface-region" html) "card region surface present"
              Expect.isTrue (contains "fuaran-appearance-outline" html) "card outline appearance present"
              Expect.isTrue (contains "fuaran-card-heading" html) "card heading present"
          }

          test "Link renders a real crawlable <a href>" {
              Expect.isTrue (contains "<a " html) "a real anchor element"
              Expect.isTrue (contains "href=\"/about\"" html) "the href destination"
              Expect.isTrue (contains "fuaran-link" html) "the link class"
              Expect.isTrue (contains "About us" html) "the link label text"
          }

          test "Markdown renders real HTML (the shared GFM renderer), not the degraded <pre>" {
              Expect.isFalse (contains "fuaran-markdown-fallback" html) "no <pre> fallback class"
              Expect.isTrue (contains "<h1" html && contains "Hello" html) "a real heading from markdown"
              Expect.isTrue (contains "<strong>bold</strong>" html) "real bold emphasis"
          }

          test "Heading renders an <h1> with the heading class" {
              Expect.isTrue (contains "<h1" html) "h1 element"
              Expect.isTrue (contains "fuaran-heading" html) "heading class"
              Expect.isTrue (contains "Scale Mastery" html) "heading text"
          }

          test "SummaryList + LabelValueRow render with resolved, formatted value" {
              Expect.isTrue (contains "fuaran-layout-summary-list" html) "summary-list layout"
              Expect.isTrue (contains "fuaran-label-value-row" html) "label-value row"
              Expect.isTrue (contains "Revenue" html) "row label"
              Expect.isTrue (contains "1234" html) "the resolved + formatted value (Static binding)"
          }

          test "Disclosure renders native <details>/<summary>, open when bound open" {
              Expect.isTrue (contains "<details" html) "details element"
              Expect.isTrue (contains "fuaran-layout-disclosure" html) "disclosure class"
              Expect.isTrue (contains "<summary" html) "summary element"
              Expect.isTrue (contains "open" html) "open attribute when Open binding resolves true"
          }

          test "Theme projects a :root CSS-variable block" {
              let themeHtml =
                  Render.renderWithTheme Defaults.theme BindingResolver.empty chromeTree

              Expect.isTrue (contains "<style>" themeHtml) "style element present"
              Expect.isTrue (contains ":root" themeHtml) ":root selector present"
              Expect.isTrue (contains "--fuaran-tone-brand-bg" themeHtml) "a theme CSS variable present"
          }

          test "renderStatic is identical to render BindingResolver.empty (Phase 434)" {
              Expect.equal
                  (Render.renderStatic chromeTree)
                  (Render.render BindingResolver.empty chromeTree)
                  "renderStatic bakes in BindingResolver.empty — output must match render with the empty sources"
          }

          test "Chart (bar/line) lowers to first-party inline SVG server-side (Phase 526)" {
              // A resolvable Bar/Line chart now renders the lowered Drawing SVG on
              // the server (D3/D4) — no client-hydration placeholder, no blank.
              let row (q: string) (v: float) : Row = Map.ofList [ "x", box q; "y", box v ]

              let chart: Node<obj> =
                  Fuaran.chart
                      "chart"
                      { Defaults.chart<obj> with
                          Kind = ChartKind.Bar
                          Source = Binding.Static(Some(Seq.ofList [ row "Q1" 10.0; row "Q2" 20.0 ]))
                          XField = "x"
                          YFields = [ "y" ] }

              let chartHtml = Render.render BindingResolver.empty chart
              Expect.isTrue (contains "class=\"fuaran-drawing\"" chartHtml) "lowered Drawing svg"
              Expect.isTrue (contains "role=\"img\"" chartHtml) "a11y role"
              Expect.isTrue (contains "fuaran-drawing-rect" chartHtml) "bar rectangles"
              Expect.isFalse (contains "fuaran-chart-ssr-placeholder" chartHtml) "no placeholder for a lowered chart"
          }

          test "Chart (Heatmap) lowers to a first-party Drawing, not a placeholder" {
              // Phase 2655 — Heatmap was the last kind without a lowering rule
              // and kept the client-hydration placeholder; it now draws its cell
              // grid server-side like every other kind.
              let chart: Node<obj> =
                  Fuaran.chart
                      "chart"
                      { Defaults.chart<obj> with
                          Kind = ChartKind.Heatmap
                          Source =
                              Binding.Static(
                                  Some(
                                      Seq.ofList
                                          [ (Map.ofList [ "x", box "a"; "row", box "r1"; "v", box 1.0 ]: Row)
                                            Map.ofList [ "x", box "b"; "row", box "r1"; "v", box 2.0 ]
                                            Map.ofList [ "x", box "a"; "row", box "r2"; "v", box 3.0 ] ]
                                  )
                              )
                          XField = "x"
                          YFields = [ "row"; "v" ] }

              let chartHtml = Render.render BindingResolver.empty chart
              Expect.isTrue (contains "class=\"fuaran-drawing\"" chartHtml) "lowered Drawing svg"
              Expect.isTrue (contains "fuaran-drawing-rect" chartHtml) "cell rectangles"
              Expect.isFalse (contains "fuaran-chart-ssr-placeholder" chartHtml) "no placeholder for a lowered chart"
          }

          test "Link href is sanitised — javascript: collapses to about:blank" {
              let evil: Node<obj> = Fuaran.link "evil" "javascript:alert(1)" "Click"

              let evilHtml = Render.render BindingResolver.empty evil
              Expect.isFalse (contains "javascript:" evilHtml) "javascript: scheme stripped"
              Expect.isTrue (contains "about:blank" evilHtml) "collapsed to about:blank"
          }

          // ── Phase 141 — server Custom-renderer registry ──────────────────────

          test "unregistered Custom node renders the labelled placeholder" {
              let custom: Node<obj> =
                  Fuaran.custom "cust" "music" "score" Map.empty Option.None []

              let html = Render.render BindingResolver.empty custom
              Expect.isTrue (contains "fuaran-kind-custom-placeholder" html) "placeholder class"
              Expect.isTrue (contains "[fuaran:custom music.score]" html) "labelled placeholder text"
          }

          test "registered server Custom renderer inlines its HTML at the tree position" {
              let custom: Node<obj> =
                  Fuaran.custom "cust" "music" "score" (Map.ofList [ "clef", JStr "treble" ]) Option.None []

              let registry =
                  Registry.empty
                  |> Registry.register "music" "score" (fun props ->
                      let clef =
                          match Map.tryFind "clef" props with
                          | Some(JStr v) -> v
                          | Some other -> Fuaran.Core.Json.render other
                          | None -> "?"

                      Markup.element "div" [ "class", "host-score"; "data-clef", clef ] [])

              let html = Render.renderWith registry BindingResolver.empty custom
              Expect.isTrue (contains "host-score" html) "host renderer output inlined"
              Expect.isTrue (contains "data-clef=\"treble\"" html) "props flowed to the host renderer"
              Expect.isFalse (contains "fuaran-kind-custom-placeholder" html) "no placeholder when registered"
          }

          test "StrictReplay content-hash mismatch routes to an error placeholder" {
              let hash: ContentHash =
                  { Algorithm = "SHA256"
                    Hash = "declared-hash"
                    Strictness = HashStrictness.StrictReplay }

              let custom: Node<obj> =
                  Fuaran.custom "cust" "music" "score" Map.empty (Some hash) []

              let registry =
                  Registry.empty
                  |> Registry.registerWithHash "music" "score" "different-hash" (fun _ ->
                      Markup.element "div" [ "class", "host-score" ] [])

              let html = Render.renderWith registry BindingResolver.empty custom
              Expect.isTrue (contains "fuaran-custom-hash-mismatch" html) "hash-mismatch class"
              Expect.isTrue (contains "data-fuaran-custom-hash-mismatch=\"strict\"" html) "strict marker"
              Expect.isFalse (contains "host-score" html) "the drifted renderer is NOT invoked"
          }

          // ─── Phase 1550 — the flipped default, on the tier it would have broken ───
          //
          //  The server renderer computes its own verdict rather than calling
          //  `CustomHash.classify*`, and its catch-all arm lumped tree-side and
          //  registry-side absence together. Under the flipped default that arm
          //  refuses EVERY hash-less `Custom` node server-side, which is exactly
          //  the upgrade break the flip is designed not to cause — so both halves
          //  are pinned here, in emitted HTML, on the shipped default with no
          //  host configuration at all.

          test "an UNCONFIGURED host refuses a mismatched Custom renderer" {
              let hash: ContentHash =
                  { Algorithm = "SHA256"
                    Hash = "declared-hash"
                    // The tree names the LENIENT posture. Before the flip an
                    // unconfigured host took the tree's word for it and rendered.
                    Strictness = HashStrictness.AdvisoryWarning }

              let custom: Node<obj> =
                  Fuaran.custom "cust" "music" "score" Map.empty (Some hash) []

              let registry =
                  Registry.empty
                  |> Registry.registerWithHash "music" "score" "different-hash" (fun _ ->
                      Markup.element "div" [ "class", "host-score" ] [])

              let html = Render.renderWith registry BindingResolver.empty custom

              Expect.isTrue
                  (contains "data-fuaran-custom-hash-mismatch=\"strict\"" html)
                  "the shipped default enforces — no installCustomHashFloor call anywhere"

              Expect.isFalse (contains "host-score" html) "the drifted renderer is NOT invoked"
          }

          test "…and renders a Custom node that declares NO hash, exactly as before" {
              // The upgrade property. A tree with no hash is the common
              // legitimate case, so the floor governs mismatch and not absence.
              let custom: Node<obj> = Fuaran.custom "cust" "music" "score" Map.empty None []

              let registry =
                  Registry.empty
                  |> Registry.registerWithHash "music" "score" "some-hash" (fun _ ->
                      Markup.element "div" [ "class", "host-score" ] [])

              let html = Render.renderWith registry BindingResolver.empty custom

              Expect.isTrue (contains "host-score" html) "the registered renderer runs"

              Expect.isFalse
                  (contains "fuaran-custom-hash-mismatch" html)
                  "and nothing is marked — there was no hash to disagree with"
          } ]

// ============================================================================
//  Phase 788 — SSR attribute-NAME injection.
//
//  The server emitter (`Markup`, which replaced Feliz.ViewEngine in Phase 2515
//  and writes the same bytes) emits `" " + name + "=\"" + value + "\""` and
//  escapes the VALUE only: nothing anywhere escapes an attribute NAME. React's
//  own attribute-name validation gives the client renderer an accidental floor
//  the server path has never had, so the key gate
//  (`Sanitize.isAllowedExtraAttributeKey`) plus the emission-site re-check
//  (`Sanitize.isSafeAttributeName`) are the whole defence here.
//
//  These assert on the real emitted HTML string, not on the predicate — the
//  predicate is pinned in `Fuaran.UI.Tests/SanitizeTests.fs`. Each negative
//  assertion is paired with a POSITIVE control proving the ExtraAttributes
//  emission path runs at all for the same tree; without it a renderer that
//  silently stopped emitting ExtraAttributes would pass every "no payload"
//  assertion vacuously.
// ============================================================================

/// The canonical payload: prefix-valid (`data-`), then a space + `=` that
/// terminate the name and open a second, live attribute.
let private injectedKey = "data-x=1 onmouseover=alert(document.domain) z"

[<Tests>]
let extraAttributeNameInjectionTests =
    testList
        "Fuaran.UI.Renderer.Server — ExtraAttributes attribute-name injection (Phase 788)"
        [ test "an injected attribute name never reaches the emitted HTML" {
              // The record-with hatch — the documented bypass of the smart
              // constructor's prefix gate, and the reachable path today (the
              // wire decoder hard-codes `extraAttributes` to None).
              let node: Node<obj> =
                  { Fuaran.heading
                        "h"
                        { Defaults.heading with
                            Text = TextSource.Literal "Title" } with
                      Fallback = None
                      ExtraAttributes = Some(Map.ofList [ injectedKey, "v"; "data-cy", "title" ])
                      Tooltip = None
                      Visible = None }

              let html = Render.render BindingResolver.empty node

              // POSITIVE CONTROL — the emission path is live for this tree, so
              // the negative assertions below are not vacuous.
              Expect.isTrue (contains "data-cy=\"title\"" html) "the safe ExtraAttributes entry IS emitted"

              Expect.isFalse (contains "onmouseover" html) "no event-handler attribute in the emitted HTML"
              Expect.isFalse (contains "alert(document.domain)" html) "no handler body in the emitted HTML"
              Expect.isFalse (contains "data-x=" html) "the injected key is dropped entirely, not partially emitted"
          }

          test "a valid data-* / aria-* key still round-trips through SSR" {
              let node: Node<obj> =
                  { Fuaran.heading
                        "h"
                        { Defaults.heading with
                            Text = TextSource.Literal "Title" } with
                      Fallback = None
                      ExtraAttributes = Some(Map.ofList [ "data-test-id", "hero"; "aria-describedby", "hint-1" ])
                      Tooltip = None
                      Visible = None }

              let html = Render.render BindingResolver.empty node
              Expect.isTrue (contains "data-test-id=\"hero\"" html) "data-* key round-trips"
              Expect.isTrue (contains "aria-describedby=\"hint-1\"" html) "aria-* key round-trips"
          }

          test "a whitespace-padded key is emitted TRIMMED, not verbatim" {
              // The gate judges `key.Trim()`; emitting the original would emit a
              // string the gate never inspected.
              let node: Node<obj> =
                  { Fuaran.heading
                        "h"
                        { Defaults.heading with
                            Text = TextSource.Literal "Title" } with
                      Fallback = None
                      ExtraAttributes = Some(Map.ofList [ "  data-cy  ", "padded" ])
                      Tooltip = None
                      Visible = None }

              let html = Render.render BindingResolver.empty node
              Expect.isTrue (contains "data-cy=\"padded\"" html) "emitted under the trimmed name"
              Expect.isFalse (contains "  data-cy  =" html) "the untrimmed name is not emitted"
          }

          test "go-red self-test: the payload IS an injection if the gate does not fire" {
              // Proves the assertions above measure something. `Markup.element` is
              // the same verbatim-name emission site `extraAttrProps` reaches;
              // handed the payload directly — i.e. with the gate bypassed — it
              // produces exactly the live handler the gate exists to stop. If a
              // future edit made this test pass with the injection absent, the
              // emission site would have gained its own escaping and the
              // negative assertions above would be measuring nothing.
              let unguarded = Markup.toHtml (Markup.element "div" [ injectedKey, "v" ] [])

              Expect.isTrue (contains "onmouseover=alert(document.domain)" unguarded) "unguarded emission IS injectable"
          }

          // ── Phase 781: the render walk is depth-bounded ─────────────────────
          //
          // This is the SHALLOWEST walk in the whole stack by a wide margin —
          // measured, roughly 15 KB of stack per node level in Release and
          // 34 KB in Debug, surviving 67 / 30 levels on the .NET default 1 MB
          // thread stack (`renderKind` is one large function whose frame carries
          // every branch's locals). It is why `WireLimits.MaxDepth` is 24 and not
          // something more generous.
          //
          // The renderer's signature is total (`Node<obj> -> string`), so refusal
          // cannot be a `Result` without breaking every caller: it emits a
          // machine-readable truncation marker instead. The fixture is built
          // ITERATIVELY — a recursive builder would overflow constructing the
          // input rather than rendering it.

          test "a subtree past MaxDepth is truncated with a marker, not rendered into a stack overflow" {
              let mutable tree: Node<obj> = Fuaran.markdown "leaf" "deep-leaf-marker"

              for i in 1 .. WireLimits.MaxDepth do
                  tree <-
                      Fuaran.dashboard
                          (sprintf "d%d" i)
                          { Defaults.dashboard<obj> with
                              Children = [ tree ] }

              let html = Render.renderStatic tree

              Expect.isTrue
                  (contains "data-fuaran-depth-exceeded" html)
                  "the over-deep subtree is replaced by a marker the host can see"

              Expect.isFalse
                  (contains "deep-leaf-marker" html)
                  "and the content past the limit is genuinely not rendered"
          }

          test "a tree exactly at MaxDepth renders in full" {
              // The complement: the guard must not truncate what the limit admits.
              let mutable tree: Node<obj> = Fuaran.markdown "leaf" "deep-leaf-marker"

              for i in 1 .. WireLimits.MaxDepth - 1 do
                  tree <-
                      Fuaran.dashboard
                          (sprintf "d%d" i)
                          { Defaults.dashboard<obj> with
                              Children = [ tree ] }

              let html = Render.renderStatic tree

              Expect.isFalse (contains "data-fuaran-depth-exceeded" html) "no truncation at the limit"
              Expect.isTrue (contains "deep-leaf-marker" html) "the leaf at exactly MaxDepth is rendered"
          } ]

// ─── Phase 1116 — the capture projection, and the floor that fully holds ────

let private captureUpload (capture: CaptureSource option) (accept: string list) : Node<obj> =
    Fuaran.fileUpload
        "up"
        { Defaults.fileUpload with
            Label = TextSource.Literal "Attach a file"
            Accept = accept
            Capture = capture }

[<Tests>]
let mediaCaptureSsrTests =
    testList
        "SSR — FileUpload capture (Phase 1116)"
        [ test "the capture keyword is a conforming HTML enumerated value, per device" {
              // Both renderers read THIS function, so the hydrated control and
              // the zero-JS floor cannot disagree about what a document
              // produces. Pinning it here rather than only through the emitted
              // markup is what makes that a property rather than a coincidence
              // of two call sites happening to match today.
              Expect.equal (MediaCapture.keyword CaptureSource.Camera) "environment" "a camera faces the world"

              Expect.equal
                  (MediaCapture.keyword CaptureSource.Microphone)
                  "user"
                  "a recording made by the reader is the reader's own side"

              for source in [ CaptureSource.Camera; CaptureSource.Microphone ] do
                  Expect.isTrue
                      (List.contains (MediaCapture.keyword source) [ "user"; "environment" ])
                      "every projected value is one of HTML's two keywords — a non-keyword value is non-conforming markup"
          }

          test "the static floor emits BOTH attributes, because one without the other does not select a device" {
              let html =
                  Render.render BindingResolver.empty (captureUpload (Some CaptureSource.Camera) [ "image/*" ])

              Expect.isTrue (contains "type=\"file\"" html) "the picker is still the control"
              Expect.isTrue (contains "capture=\"environment\"" html) "the capture request rides the static markup"

              Expect.isTrue
                  (contains "accept=\"image/*\"" html)
                  "…and so does the filter that decides WHICH device the keyword opens"
          }

          test "a microphone capture projects its own pair" {
              let html =
                  Render.render BindingResolver.empty (captureUpload (Some CaptureSource.Microphone) [ "audio/*" ])

              Expect.isTrue (contains "capture=\"user\"" html) "the microphone keyword"
              Expect.isTrue (contains "accept=\"audio/*\"" html) "beside the audio filter"
          }

          test "go-red check: an upload declaring no capture emits no capture attribute" {
              // The polarity, visible in the markup as well as on the wire. A
              // host that emitted a default keyword would open a camera on every
              // upload ever written.
              let html = Render.render BindingResolver.empty (captureUpload None [ ".csv" ])

              Expect.isFalse (contains "capture=" html) "nothing is declared, so nothing is requested"
              Expect.isTrue (contains "accept=\".csv\"" html) "the filter is still emitted on its own"
          }

          test "go-red check: an upload with no accept list emits no accept attribute" {
              let html = Render.render BindingResolver.empty (captureUpload None [])
              Expect.isFalse (contains "accept=" html) "an empty list is absence, not an empty attribute"
          }

          test "the accept-selects-device predicate is the one the validator reads" {
              // Pinned here beside the projection because the two halves are one
              // decision: the renderer projects, and never repairs, precisely
              // because this predicate reports instead.
              Expect.isTrue
                  (MediaCapture.acceptSelectsDevice CaptureSource.Camera [ "video/*" ])
                  "a platform camera records clips from the same surface it takes stills from"

              Expect.isFalse
                  (MediaCapture.acceptSelectsDevice CaptureSource.Camera [ ".jpg" ])
                  "an extension names files on a disk; a capture device hands back whatever container it likes"

              Expect.isFalse
                  (MediaCapture.acceptSelectsDevice CaptureSource.Microphone [])
                  "an empty list admits the device without choosing it, and choosing is the point"

              Expect.isFalse
                  (MediaCapture.acceptSelectsDevice CaptureSource.Microphone [ "*/*" ])
                  "…and so does */*, for the same reason"
          } ]

// ============================================================================
//  Phase 1648 — the auto-bound value slot whose default is `None`.
//
//  `Fuaran.UI.Renderer.Server` 0.70.0 threw a NullReferenceException rendering
//  a `Combobox` field with no value binding — the commonest shape the docs
//  teach, and the shape the decoder synthesises for any wire tree that omits
//  the slot. Isolated with single-field probes: Text, Choice, Rating and Tokens
//  were all fine, because every one of their `ControlValueDefaults` is a `Some`.
//  `combobox` is `None` (deliberately: "no selection" is what a combobox's
//  absent value means, and the codec's collapse keys off it), so
//  `Binding.State(id, None)` resolved through `resolve`'s `Unchecked.defaultof`
//  arm to a NULL string, `Option.defaultValue` did not replace it — it only
//  replaces `None` — and `Feliz.ViewEngine`'s `mkAttr` threw on the null value.
//
//  A whole document failed to render for one field, so the assertion is on the
//  RENDER SUCCEEDING as much as on what it emits.
// ============================================================================

let private fieldForm (fieldId: string) (kind: FormFieldKind<obj>) : Node<obj> =
    Fuaran.form
        "frm"
        { Defaults.form<obj> with
            Fields =
                [ { Defaults.formField<obj> with
                      Id = fieldId
                      Label = TextSource.Literal "Label"
                      Kind = kind } ] }

[<Tests>]
let valuelessAutoBoundFieldTests =
    testList
        "Fuaran.UI.Renderer.Server — a value-less auto-bound field (Phase 1648)"
        [ test "a Combobox with no value binding renders" {
              let html =
                  Render.renderStatic (
                      fieldForm "pick" (FormFieldKind.Combobox(true, None, Binding.Static(Some []), None))
                  )

              Expect.isTrue
                  (contains "fuaran-combobox-input" html)
                  "the combobox's own input is emitted — before Phase 1648 this call threw and the document rendered not at all"

              Expect.isTrue (contains "value=\"\"" html) "and its value is the empty entry, never a null"
          }

          test "every FormFieldKind whose value slot may be omitted renders" {
              // The single-field probe set, kept as a suite rather than as a
              // session's scratch: `ControlValueDefaults` gains entries, and the
              // next `None` default is the next instance of this defect. A kind
              // added here costs one line; discovering it in a consumer's
              // browser costs a release.
              let kinds: (string * FormFieldKind<obj>) list =
                  [ "Text", FormFieldKind.Text(None, None)
                    "Number", FormFieldKind.Number(None, None)
                    "TextArea", FormFieldKind.TextArea(None, None, 3)
                    "Checkbox", FormFieldKind.Checkbox(None, None)
                    "Toggle", FormFieldKind.Toggle(None, None)
                    "Choice", FormFieldKind.Choice(Binding.Static(Some []), None, None)
                    "Combobox", FormFieldKind.Combobox(true, None, Binding.Static(Some []), None)
                    "Rating", FormFieldKind.Rating(false, 5, None, None)
                    "Color", FormFieldKind.Color(None, None)
                    "Tokens", FormFieldKind.Tokens(true, None, None, None) ]

              for name, kind in kinds do
                  let html =
                      try
                          Render.renderStatic (fieldForm "f" kind)
                      with e ->
                          failtestf
                              "%s with an omitted value slot threw %s: %s. The decoder synthesises exactly this shape for a wire tree that omits the slot, so a throw here is a whole document lost."
                              name
                              (e.GetType().Name)
                              e.Message

                  Expect.isTrue (html.Length > 0) (sprintf "%s emitted markup" name)
          } ]

// ============================================================================
//  Phase 1648 — the four SSR↔CSR class-emission divergences (Phase 431's
//  field-findings).
//
//  The Phase 431 coverage test aliased the STYLING consequence of each of these
//  through declared absences, so the reference sheet stayed correct while the
//  EMISSION divergence stood — and each aliased pair is a trap for any host
//  whose own CSS or DOM query selects on the class the CLIENT gave it and meets
//  the server's instead. Three of the four were also plain defects in the
//  markup: an invalid input type, a dropped help slot, and a missing chip-kind
//  suffix.
// ============================================================================

[<Tests>]
let ssrCsrEmissionParityTests =
    testList
        "Fuaran.UI.Renderer.Server — SSR↔CSR class emission (Phase 1648)"
        [ test "a plain text field carries the client's `fuaran-form-input`, not the coarse field-control class" {
              let html =
                  Render.renderStatic (
                      fieldForm
                          "name"
                          (FormFieldKind.Text(Some(FieldValue.ofText (Binding.State("name", Some ""))), None))
                  )

              Expect.isTrue (contains "fuaran-form-input" html) "the split vocabulary the client emits"
          }

          test "a textarea carries `fuaran-form-textarea`" {
              let html =
                  Render.renderStatic (
                      fieldForm
                          "notes"
                          (FormFieldKind.TextArea(Some(FieldValue.ofText (Binding.State("notes", Some ""))), None, 3))
                  )

              Expect.isTrue (contains "fuaran-form-textarea" html) "the textarea's own class"
          }

          test "a date field carries the input class AND the per-kind modifier" {
              let html =
                  Render.renderStatic (
                      fieldForm
                          "when"
                          (FormFieldKind.DateTime(
                              Some(FieldValue.ofText (Binding.State("when", Some ""))),
                              None,
                              DateTimeVariant.Date,
                              None,
                              None,
                              None
                          ))
                  )

              Expect.isTrue
                  (contains "fuaran-form-input fuaran-form-date" html)
                  "both, in the order the client emits them"
          }

          test "a Choice is a <select>, not `<input type=\"choice\">`" {
              // `choice` is not an HTML input type, so every browser fell back
              // to `type="text"` per the invalid-value default: a no-script
              // reader met a free-text box where the hydrated page shows a
              // dropdown, and could submit a value no option offered.
              let options =
                  Binding.Static(
                      Some(
                          [ { Value = "a"
                              Label = TextSource.Literal "Alpha" }
                            { Value = "b"
                              Label = TextSource.Literal "Beta" } ]
                          : SelectOption list
                      )
                  )

              let html =
                  Render.renderStatic (fieldForm "pick" (FormFieldKind.Choice(options, None, None)))

              Expect.isFalse (contains "type=\"choice\"" html) "the invalid input type is gone"
              Expect.isTrue (contains "<select" html) "and the control is a real select"
              Expect.isTrue (contains "fuaran-form-select" html) "carrying the client's class"

              Expect.isTrue
                  (contains "Alpha" html)
                  "with its options in the markup, where a no-script reader can choose one"

              Expect.isTrue (contains "Beta" html) "both of them"
          }

          test "a Choice marks the resolved option selected" {
              let options =
                  Binding.Static(
                      Some(
                          [ { Value = "b"
                              Label = TextSource.Literal "Beta" } ]
                          : SelectOption list
                      )
                  )

              let html =
                  Render.renderStatic (
                      fieldForm
                          "pick"
                          (FormFieldKind.Choice(options, Some(FieldValue.ofText (Binding.Static(Some "b"))), None))
                  )

              Expect.isTrue
                  (contains "selected" html)
                  "a static render that cannot say which option is chosen shows the placeholder to a reader who already chose"
          }

          test "FormField.Help is emitted — it was dropped entirely" {
              let field: FormField<obj> =
                  { Defaults.formField<obj> with
                      Id = "email"
                      Label = TextSource.Literal "Email"
                      Help = Some(TextSource.Literal "We never share it.")
                      Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.State("email", Some ""))), None) }

              let html =
                  Render.renderStatic (
                      Fuaran.form
                          "frm"
                          { Defaults.form<obj> with
                              Fields = [ field ] }
                  )

              Expect.isTrue (contains "fuaran-form-help" html) "the client's help class"

              Expect.isTrue
                  (contains "We never share it." html)
                  "and the text — the static floor is the reader least able to work a control without its help"
          }

          test "a filter chip carries the kind suffix on BOTH renderers' shared table" {
              // The suffix table is `Theme.filterKindClass` now, so this asserts
              // the server still reads it and the client reads the same one.
              let spec: FilterSpec<obj> =
                  { Defaults.filter<obj> with
                      Name = "amount"
                      Label = TextSource.Literal "Amount"
                      Kind = FormFieldKind.Range(None, None, None, None, None) }

              let html = Render.renderStatic (Fuaran.filters "flt" [ spec ])

              Expect.isTrue (contains "fuaran-filter fuaran-filter-range" html) "the chip's kind suffix"
              Expect.equal (Theme.filterKindClass spec.Kind) "range" "and the shared table is what produced it"
          } ]

// ─── Phase 1812 — the behind reader renders the fallback, or the placeholder ─

[<Tests>]
let behindReaderSsrTests =
    testList
        "SSR — BehindView (Phase 1812)"
        [ test "a Rendered view renders exactly as the node itself does" {
              let fb = Fuaran.markdown "h1-fallback" "A hologram would appear here."

              Expect.equal
                  (Render.renderBehind BindingResolver.empty (BehindView.Rendered fb))
                  (Render.renderStatic fb)
                  "the lifted fallback IS a node; nothing about it is degraded"
          }

          test "a Placeholder view is the labelled degrade — kind and the declared profile" {
              let html =
                  Render.renderBehind BindingResolver.empty (BehindView.Placeholder("hologram", Some "core@1.4"))

              Expect.isTrue (contains "fuaran-unknown-placeholder" html) "the placeholder class"

              Expect.isTrue
                  (contains "data-fuaran-kind=\"hologram\"" html)
                  "the kind, so a reader can name what it lacks"

              Expect.isTrue (contains "data-fuaran-requires=\"core@1.4\"" html) "the declared profile"
              Expect.isTrue (contains ">needs core@1.4<" html) "the §15.3 label"

              let bare =
                  Render.renderBehind BindingResolver.empty (BehindView.Placeholder("hologram", None))

              Expect.isTrue (contains ">unknown kind hologram<" bare) "no profile declared — the kind by name"
              Expect.isFalse (contains "data-fuaran-requires" bare) "and no requires attribute"
          }

          test "`accessibility.speak` changes no visual or ARIA output" {
              let named =
                  { Fuaran.markdown "m" "body" with
                      Accessibility =
                          Some
                              { Defaults.Accessibility.empty with
                                  Label = Some(Binding.Static(Some "Service status")) } }

              let spoken =
                  { named with
                      Accessibility =
                          named.Accessibility
                          |> Option.map (fun a ->
                              { a with
                                  Speak = Some(TextSource.Literal "Service status: all systems operational.") }) }

              Expect.equal (Render.renderStatic spoken) (Render.renderStatic named) "inert to the visual renderer"

              Expect.isFalse
                  (contains "all systems operational" (Render.renderStatic spoken))
                  "and never leaks into the markup"
          } ]

[<Tests>]
let limitsAndAmplificationTests =
    let countOccurrences (needle: string) (haystack: string) =
        let rec loop (from: int) (n: int) =
            match haystack.IndexOf(needle, from, System.StringComparison.Ordinal) with
            | -1 -> n
            | i -> loop (i + needle.Length) (n + 1)

        loop 0 0

    let decodeOrFail (label: string) (json: string) =
        match Fuaran.UI.Ops.JsonDecode.decodeNodeObj json with
        | Ok node -> node
        | Error err -> failtestf "%s: decode failed: %A" label err

    testList
        "Server Render & Projections — §21 amplification & recursion limits (Phase 3035)"
        [ test "shared limits/ FragmentRef DAG, cycle, and Skeleton cumulative row limits" {
              match Fuaran.Tests.CorpusRoot.tryFind () with
              | None -> ()
              | Some root ->
                  let read (name: string) =
                      System.IO.File.ReadAllText(System.IO.Path.Combine(root, "limits", name))

                  let dagOver =
                      decodeOrFail "fragment-dag-explosion" (read "fragment-dag-explosion.json")

                  let dagHtml = Render.renderStatic dagOver

                  Expect.isTrue
                      (contains "data-fuaran-fragment-budget=\"exceeded\"" dagHtml)
                      "DAG capped cleanly with marker"

                  let emailDag = Email.renderStatic dagOver
                  Expect.isTrue (contains "fuaran:fragment budget exceeded" emailDag) "Email projection caps DAG"
                  let _cardDag = AdaptiveCard.projectStatic dagOver
                  let _speechDag = Speech.projectStatic dagOver

                  let dagOk =
                      decodeOrFail "fragment-dag-within-budget" (read "fragment-dag-within-budget.json")

                  let dagOkHtml = Render.renderStatic dagOk
                  Expect.isFalse (contains "data-fuaran-fragment-budget" dagOkHtml) "small DAG is untruncated"
                  Expect.isTrue (contains "leaf" dagOkHtml) "small DAG renders leaves"

                  let cyc = decodeOrFail "fragment-cycle" (read "fragment-cycle.json")
                  let cycHtml = Render.renderStatic cyc
                  Expect.isTrue (contains "fuaran-fragment-cycle-placeholder" cycHtml) "SSR handles FragmentRef cycle"
                  let emailCyc = Email.renderStatic cyc
                  Expect.isTrue (contains "fuaran:fragment cycle" emailCyc) "Email handles FragmentRef cycle"
                  let _cardCyc = AdaptiveCard.projectStatic cyc
                  let _speechCyc = Speech.projectStatic cyc

                  for overSkel in
                      [ "skeleton-cumulative-over-limit.json"
                        "skeleton-cumulative-via-fragment.json" ] do
                      let skNode = decodeOrFail overSkel (read overSkel)
                      let skHtml = Render.renderStatic skNode
                      let rowCount = countOccurrences "fuaran-skeleton-row" skHtml

                      Expect.equal
                          rowCount
                          WireLimits.MaxSkeletonRows
                          (sprintf "%s caps cumulative rows at MaxSkeletonRows" overSkel)

                      Expect.isTrue
                          (contains "data-fuaran-skeleton-truncated=\"true\"" skHtml)
                          (sprintf "%s marks skeleton truncated" overSkel)

                  let okSkel =
                      decodeOrFail "skeleton-cumulative-within-limit" (read "skeleton-cumulative-within-limit.json")

                  let okSkelHtml = Render.renderStatic okSkel

                  Expect.equal
                      (countOccurrences "fuaran-skeleton-row" okSkelHtml)
                      WireLimits.MaxSkeletonRows
                      "within-limit renders full 10 000 rows"

                  Expect.isFalse
                      (contains "data-fuaran-skeleton-truncated" okSkelHtml)
                      "within-limit emits no truncated attr"
          }

          test "BindingResolver.resolve caps nested Binding chains past MaxDepth without stack overflow" {
              let mutable b: Binding<string> = Binding.Static(Some "leaf")

              for _ in 1 .. WireLimits.MaxDepth do
                  b <- Binding.Local(LocalFlushTrigger.OnBlur, (fun s -> s), b, None, (fun s -> Ok s), None, None)

              match BindingResolver.resolve BindingResolver.empty b with
              | BindingResolver.Errored msg ->
                  Expect.isTrue (contains "Binding nesting depth" msg) "errored message names Binding nesting depth"
              | other -> failtestf "expected Errored on 25-level Binding.Local, got %A" other
          }

          test "Phase 3364 (D108): FilterSpec.Disabled and FormField.Disabled emit disabled, aria-disabled, and classes" {
              let lockedToggle =
                  { Defaults.filter<obj> with
                      Name = "locked"
                      Label = TextSource.Literal "Locked"
                      Kind = FormFieldKind.Toggle(Some(Binding.Static(Some(Fuaran.Core.JBool false))), None) }
                  |> Filter.withDisabled (Binding.Static(Some true))

              let lockedRating =
                  { Defaults.filter<obj> with
                      Name = "stars"
                      Label = TextSource.Literal "Stars"
                      Kind = FormFieldKind.Rating(false, 5, None, Some(Binding.Static(Some(Fuaran.Core.JFloat 3.0)))) }
                  |> Filter.withDisabled (Binding.Static(Some true))

              let flHtml =
                  Render.renderStatic (Fuaran.filters "fl-3364" [ lockedToggle; lockedRating ])

              Expect.isTrue (contains "fuaran-filter-disabled" flHtml) "disabled chip carries fuaran-filter-disabled"
              Expect.isTrue (contains "disabled" flHtml) "disabled chip control carries native disabled"

              Expect.isTrue
                  (contains "aria-disabled=\"true\"" flHtml)
                  "composite rating chip carries aria-disabled=true"

              let lockedField =
                  { Defaults.formField<obj> with
                      Id = "email"
                      Label = TextSource.Literal "Email"
                      Required = true
                      Kind = FormFieldKind.Text(Some(FieldValue.ofText (Binding.Static(Some "a@b.c"))), None) }
                  |> Field.withDisabled (Binding.Static(Some true))

              let fmHtml =
                  Render.renderStatic (
                      Fuaran.form
                          "fm-3364"
                          { Defaults.form<obj> with
                              Fields = [ lockedField ] }
                  )

              Expect.isTrue
                  (contains "fuaran-field-disabled" fmHtml)
                  "disabled form field carries fuaran-field-disabled"

              Expect.isTrue (contains "disabled" fmHtml) "disabled form field input carries native disabled"
          } ]
