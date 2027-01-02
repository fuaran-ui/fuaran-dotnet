module Fuaran.UI.Renderer.Server.Tests.SsrParityTests

// ============================================================================
//  SSR class+ARIA parity conformance corpus (Phase 142).
//
//  Makes the class-name + ARIA parity between the renderers executable, so the
//  two-renderer invariant can't silently drift — the same discipline
//  `wire-format-fixtures/` applies to the codec.
//
//  How parity is locked on .NET:
//
//   1. **The shared spine (provably identical).** Both the Feliz client renderer
//      (`Render.fs`) and the Feliz.ViewEngine server renderer wrap every node in
//      `class="<Theme.nodeClassName node.Kind node.Style>"` and project
//      `Accessibility` via the same `Fuaran.UI.Renderer.Accessibility`
//      `.Core` function. This corpus asserts the SERVER output's outer wrapper
//      equals `Theme.nodeClassName` for the node — so any change to the shared
//      class vocabulary (which BOTH renderers consume) is caught here, and the
//      ARIA projection is the same function on both sides by construction.
//
//   2. **The per-kind body (golden corpus).** The body class names are literals
//      re-emitted in each renderer's per-kind arm — the genuine drift surface.
//      This corpus pins the canonical `fuaran-*` body classes + `role` / `aria-*`
//      attributes the server MUST emit per kind. A deliberate class-name change
//      in the server renderer fails the matching assertion (the lock works on
//      the server tier); the client tier is held against the same golden by the
//      catalog's Phase 12.S Feliz-parity tests + code review.
//
//  The F# Feliz client renderer cannot render to an HTML string on .NET (its
//  `ReactElement` is opaque — which is exactly why `Feliz.ViewEngine` exists as
//  a separate backend), so a byte-level client-vs-server diff isn't expressible
//  here; this corpus is the executable contract both tiers conform to.
//
//  Forward-coupling: adding a `NodeKind` / changing a `fuaran-*` class name
//  extends this corpus in the same change-set (the server-renderer analog of the
//  WIRE_FORMAT.md §11 rule). See `docs/SSR.md` "SSR parity contract".
// ============================================================================

open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Server

let private contains (needle: string) (haystack: string) =
    haystack.Contains(needle, System.StringComparison.Ordinal)

/// Render for THIS corpus (Phase 1026).
///
/// The corpus asks a question about the class + ARIA vocabulary, so it renders
/// under a policy that admits every destination. That is not a weakening: the
/// ambient default-deny has its own dedicated corpus in `EgressRenderTests`,
/// and leaving it switched on here would mean a class-name regression and an
/// egress-policy change produced the same failure output — a corpus that cannot
/// say which of two things broke is worth much less than two that can.
///
/// Several fixtures below are `mailto:` links, which the DEFAULT policy refuses
/// (`AllowNonNetwork = false`); rendering them under `permissiveEgress` is what
/// keeps them testing the anchor shape rather than the policy.
let private renderHtml (sources: BindingResolver.BindingSources) (node: Node<obj>) : string =
    Render.renderWithEgress Sanitize.permissiveEgress Registry.empty sources node

/// A parity fixture: a canonical node + the `fuaran-*` classes / ARIA tokens the
/// server HTML must carry for it (the golden body vocabulary).
type private Fixture =
    { Name: string
      Node: Node<obj>
      Expected: string list }

// ─── Canonical node builders ────────────────────────────────────────────────

let private leaf id : Node<obj> = Fuaran.markdown id "x"

let private fixtures: Fixture list =
    [ { Name = "Layout/Stack"
        Node =
          Fuaran.stack
              "stk"
              { Defaults.stack<obj> with
                  Children = [ leaf "a"; leaf "b" ] }
        Expected = [ "fuaran-layout-stack"; "fuaran-stack-vertical" ] }

      { Name = "Layout/Card"
        Node =
          Fuaran.card
              "crd"
              { Defaults.card<obj> with
                  Heading = Some(TextSource.Literal "H")
                  Children = [ leaf "a" ] }
        Expected =
          [ "fuaran-box-section"
            "fuaran-surface-region"
            "fuaran-appearance-outline"
            "fuaran-card-heading"
            "fuaran-card-body" ] }

      // The inline style must use the CSS property name, never the client
      // arm's camelCase `gridTemplateColumns` — Feliz.ViewEngine emits the
      // key verbatim, and CSS ignores camelCase names, so a camelCase
      // emission silently renders every SSR grid single-column.
      { Name = "Layout/GridLayout"
        Node =
          Fuaran.gridLayout
              "grd"
              { Defaults.gridLayout<obj> with
                  Cols = 3
                  Children = [ leaf "a" ] }
        Expected = [ "fuaran-layout-grid"; "grid-template-columns:repeat(3, 1fr)" ] }

      { Name = "Layout/GridLayoutTemplated"
        Node =
          Fuaran.gridLayoutTemplated
              "grdt"
              "repeat(auto-fit, minmax(15rem, 1fr))"
              { Defaults.gridLayout<obj> with
                  Children = [ leaf "a" ] }
        Expected =
          [ "fuaran-layout-grid fuaran-layout-grid-declared"
            "grid-template-columns:repeat(auto-fit, minmax(15rem, 1fr))" ] }

      // Phase 3206 — the narrow-screen rules cannot read a grid's template, so
      // a grid from a count of one, and a masonry of one, say so in a class.
      { Name = "Layout/GridLayoutSingle"
        Node =
          Fuaran.gridLayout
              "grd1"
              { Defaults.gridLayout<obj> with
                  Cols = 1
                  Children = [ leaf "a" ] }
        Expected =
          [ "fuaran-layout-grid fuaran-layout-grid-single"
            "grid-template-columns:repeat(1, 1fr)" ] }

      { Name = "Layout/MasonrySingle"
        Node =
          Fuaran.masonryLayout
              "msn1"
              { Defaults.masonryLayout<obj> with
                  Cols = 1
                  Children = [ leaf "a" ] }
        Expected = [ "fuaran-layout-masonry fuaran-layout-masonry-single"; "column-count:1" ] }

      { Name = "Layout/Disclosure"
        Node =
          Fuaran.disclosure
              "dsc"
              { Defaults.disclosure<obj> with
                  Heading = TextSource.Literal "More"
                  Children = [ leaf "a" ] }
        Expected =
          [ "fuaran-layout-disclosure"
            "fuaran-disclosure-summary"
            "fuaran-disclosure-body"
            "<details"
            "<summary" ] }

      { Name = "Layout/Tabs"
        Node =
          Fuaran.tabs
              "tbs"
              { Defaults.tabs<obj> with
                  Children = [ leaf "a"; leaf "b" ]
                  TabHeaders =
                      Some
                          [ { Label = TextSource.Literal "One"
                              Icon = Some "one-glyph"
                              Disabled = Option.None }
                            { Label = TextSource.Literal "Two"
                              Icon = Option.None
                              Disabled = Option.None } ] }
        Expected =
          [ "fuaran-layout-tabs"
            "fuaran-tabs-bar"
            "role=\"tablist\""
            "role=\"tab\""
            "aria-selected"
            "role=\"tabpanel\""
            // Icon-contract: the uniform empty hook, name on `data-icon`.
            "fuaran-icon fuaran-tab-icon"
            "data-icon=\"one-glyph\"" ] }

      // Switch (Phase 392): SSR renders the initial match. With empty sources
      // the state key does not resolve, so the Default child renders — proving
      // the server emits the initial (default) branch inline under the
      // `fuaran-kind-switch` wrapper, byte-comparably to the client's first
      // render (the hydration-parity property, docs/SSR.md).
      { Name = "Switch (state-bound conditional — default branch)"
        Node =
          Fuaran.switch
              "sw"
              { Defaults.switch<obj> with
                  On = Binding.State("view", None)
                  Cases =
                      [ { Match = Some "details"
                          When = None
                          Child = leaf "d" } ]
                  Default =
                      Fuaran.heading
                          "sw-def"
                          { Defaults.heading with
                              Level = 2
                              Text = TextSource.Literal "Pick one" } }
        Expected = [ "fuaran-kind-switch"; "fuaran-heading"; "<h2" ] }

      { Name = "Display/Heading"
        Node =
          Fuaran.heading
              "hd"
              { Defaults.heading with
                  Level = 2
                  Text = TextSource.Literal "T" }
        Expected = [ "fuaran-heading"; "<h2" ] }

      { Name = "Display/Metric"
        Node =
          Fuaran.metric
              "mt"
              { Defaults.metric with
                  Label = TextSource.Literal "Rev"
                  Value = Binding.Static(Some 9.0)
                  Icon = Some "trend-glyph" }
        Expected =
          [ "fuaran-metric"
            "fuaran-metric-label"
            "fuaran-metric-value"
            "fuaran-icon fuaran-metric-icon"
            "data-icon=\"trend-glyph\"" ] }

      { Name = "Display/Fact (icon-contract hook)"
        Node =
          Fuaran.factSpec
              "fct"
              { Defaults.fact with
                  Label = TextSource.Literal "Patient"
                  Value = TextSource.Literal "Alice"
                  Icon = Some "user-glyph" }
        Expected =
          [ "fuaran-fact"
            "fuaran-fact-label"
            "fuaran-fact-value"
            "fuaran-icon fuaran-fact-icon"
            "data-icon=\"user-glyph\""
            "aria-hidden=\"true\"" ] }

      { Name = "Display/Link"
        Node = Fuaran.link "lk" "/x" "X"
        Expected = [ "fuaran-link"; "<a "; "href=\"/x\"" ] }

      { Name = "Display/Callout"
        Node =
          Fuaran.callout
              "cl"
              { Defaults.callout with
                  Body = TextSource.Literal "B"
                  Icon = Some "info-glyph" }
        Expected =
          [ "fuaran-callout"
            "fuaran-callout-body"
            "fuaran-icon fuaran-callout-icon"
            "data-icon=\"info-glyph\"" ] }

      { Name = "Input/Button"
        Node =
          Fuaran.primaryButton
              "btn"
              { Defaults.button<obj> with
                  Label = TextSource.Literal "Go"
                  Icon = Some "go-glyph" }
        Expected =
          [ "fuaran-button"
            "fuaran-button-primary"
            "<button"
            "fuaran-icon fuaran-button-icon"
            "data-icon=\"go-glyph\"" ] }

      { Name = "Visualisation/Grid (static-table mode — staticRows via Fuaran.table)"
        Node =
          Fuaran.table
              "tbl"
              { Defaults.table<obj> with
                  Headers = [ TextSource.Literal "H" ]
                  Rows = [ [ TextSource.Literal "v" ] ] }
        Expected =
          [ "fuaran-table"
            "fuaran-table-header"
            "fuaran-table-row"
            "fuaran-table-cell" ] }

      // Phase 526 — a Bar/Line chart lowers to a first-party Drawing (D3/D4); the
      // server emits the inline SVG, not the hydration placeholder.
      { Name = "Visualisation/Chart (bar → lowered inline SVG)"
        Node =
          Fuaran.chart
              "cht"
              { Defaults.chart<obj> with
                  Kind = ChartKind.Bar
                  Source = Binding.Static(Some(Seq.ofList [ (Map.ofList [ "x", box "Q1"; "y", box 10.0 ]: Row) ]))
                  XField = "x"
                  YFields = [ "y" ] }
        Expected = [ "fuaran-drawing"; "fuaran-drawing-rect"; "role=\"img\""; "<svg" ] }

      // Phase 2655 — Heatmap, the last kind to gain a lowering rule, draws its
      // cell grid as a first-party Drawing like every other kind.
      { Name = "Visualisation/Chart (Heatmap — lowered cell grid)"
        Node =
          Fuaran.chart
              "cht2"
              { Defaults.chart<obj> with
                  Kind = ChartKind.Heatmap
                  Source =
                      Binding.Static(
                          Some(Seq.ofList [ (Map.ofList [ "x", box "a"; "row", box "r1"; "v", box 1.0 ]: Row) ])
                      )
                  XField = "x"
                  YFields = [ "row"; "v" ] }
        Expected = [ "fuaran-drawing"; "fuaran-drawing-rect"; "role=\"img\""; "<svg" ] }

      { Name = "Custom (unregistered placeholder)"
        Node = Fuaran.custom "cu" "m" "c" Map.empty Option.None []
        Expected = [ "fuaran-kind-custom-placeholder" ] }

      // ── Phase 287/289 vocabulary-completion primitives ─────────────────────
      { Name = "Display/Image"
        Node =
          Fuaran.imageSpec
              "img"
              { Defaults.image with
                  Src = Binding.Static(Some "/a.png")
                  Alt = TextSource.Literal "Alt"
                  Variant = ImageVariant.Avatar }
        Expected =
          [ "fuaran-image"
            "fuaran-image-avatar"
            "<img"
            "src=\"/a.png\""
            "alt=\"Alt\"" ] }

      // Phase 1077 — the presentation tokens' class + attribute vocabulary.
      // A separate fixture rather than an extension of the one above, so a
      // regression names which half broke: the variant mapping or the
      // presentation mapping.
      { Name = "Display/Image (Phase 1077 presentation tokens)"
        Node =
          Fuaran.imageSpec
              "imgp"
              { Defaults.image with
                  Src = Binding.Static(Some "/hero.jpg")
                  Alt = TextSource.Literal "Hero"
                  Fit = ImageFit.Cover
                  AspectRatio = ImageAspect.SixteenNine
                  Loading = ImageLoading.Lazy }
        Expected =
          [ "fuaran-image"
            "fuaran-image-fit-cover"
            "fuaran-image-aspect-sixteen-nine"
            "loading=\"lazy\"" ] }

      // Phase 1078 — the caption's structural vocabulary. The `<figure>` and
      // `<figcaption>` element names are pinned alongside the classes because
      // the semantics live in the ELEMENTS: an assistive technology binds the
      // caption to the image on the `figure`/`figcaption` pair, and a wrapper
      // that carried the same classes on two `<div>`s would look identical in
      // a class-only assertion and be worthless to a screen reader.
      { Name = "Display/Image (Phase 1078 caption — literal)"
        Node =
          Fuaran.imageSpec
              "imgc"
              { Defaults.image with
                  Src = Binding.Static(Some "/harbour.jpg")
                  Alt = TextSource.Literal "Fishing boats moored at first light"
                  Caption = Some(TextSource.Literal "The harbour at dawn") }
        Expected =
          [ "<figure class=\"fuaran-image-figure\">"
            "<figcaption class=\"fuaran-image-figure-caption\">The harbour at dawn</figcaption>"
            "</figure>" ] }

      // Phase 1080 — the srcSet emission vocabulary. The candidates are
      // authored DESCENDING and the expectation is the ASCENDING string, so
      // this fixture pins the renderer's sort as well as its spelling: a
      // renderer that emitted authored order would produce a `srcset`
      // containing all the same URLs and fail here.
      { Name = "Display/Image (Phase 1080 srcSet — ascending, with sizes)"
        Node =
          Fuaran.imageSpec
              "imgs"
              { Defaults.image with
                  Src = Binding.Static(Some "/harbour.jpg")
                  Alt = TextSource.Literal "Harbour"
                  SrcSet =
                      [ { Src = Binding.Static(Some "/harbour-1600.jpg")
                          Width = 1600 }
                        { Src = Binding.Static(Some "/harbour-800.jpg")
                          Width = 800 }
                        { Src = Binding.Static(Some "/harbour-400.jpg")
                          Width = 400 } ] }
        Expected =
          [ "srcset=\"/harbour-400.jpg 400w, /harbour-800.jpg 800w, /harbour-1600.jpg 1600w\""
            "sizes=\"100vw\"" ] }

      // Phase 1079 — the expansion affordance's structural vocabulary. Like the
      // caption fixture above, the ELEMENT name is pinned and not only the
      // class: the whole no-JS claim is that this is an `<a href>`, and a
      // `<span class="fuaran-image-expand">` carrying a data attribute would
      // pass a class-only assertion while giving a scriptless reader nothing.
      // The `href` is pinned to the same value as the `src` because that is the
      // contract — the expansion goes to the asset the image already names.
      { Name = "Display/Image (Phase 1079 expandable — a real anchor to the asset)"
        Node =
          Fuaran.imageSpec
              "imge"
              { Defaults.image with
                  Src = Binding.Static(Some "/harbour.jpg")
                  Alt = TextSource.Literal "Harbour"
                  Expandable = true }
        Expected =
          [ "<a class=\"fuaran-image-expand\" href=\"/harbour.jpg\" data-fuaran-expandable=\"\">"
            "<img class=\"fuaran-image\" src=\"/harbour.jpg\" alt=\"Harbour\">"
            "</a>" ] }

      // Phase 1079 — the NESTING, pinned as a fixture rather than left to the
      // prose. `<figure>` wraps `<a>` wraps `<img>`, and the `<figcaption>` is
      // the anchor's SIBLING: the caption is outside the link target because it
      // is prose a reader selects and quotes, not a second click surface.
      // Asserting the two opening tags in order is what catches the inversion
      // (anchor outside figure), which would carry every one of these classes.
      { Name = "Display/Image (Phase 1079 expandable + caption — figure wraps anchor wraps img)"
        Node =
          Fuaran.imageSpec
              "imgef"
              { Defaults.image with
                  Src = Binding.Static(Some "/harbour.jpg")
                  Alt = TextSource.Literal "Harbour"
                  Expandable = true
                  Caption = Some(TextSource.Literal "The harbour at dawn") }
        Expected =
          [ "<figure class=\"fuaran-image-figure\"><a class=\"fuaran-image-expand\" href=\"/harbour.jpg\" data-fuaran-expandable=\"\">"
            "</a><figcaption class=\"fuaran-image-figure-caption\">The harbour at dawn</figcaption></figure>" ] }

      // ── Phase 1076: the media transport ───────────────────────────────────
      //
      // Four fixtures, and each pins something the WIRE corpus structurally
      // cannot: the corpus pins bytes, and every claim below is about markup.
      { Name = "Display/Media (video — element, class, label, transport)"
        Node =
          Fuaran.mediaSpec
              "mv"
              { Defaults.media with
                  Src = Binding.Static(Some "/walkthrough.mp4")
                  Label = TextSource.Literal "Studio walkthrough" }
        Expected =
          [ "<video"
            "class=\"fuaran-media fuaran-media-video\""
            "src=\"/walkthrough.mp4\""
            "aria-label=\"Studio walkthrough\""
            "controls=\"true\"" ] }

      // THE PROBE. The pairing is the one rule on this kind whose violation is
      // silent: an unmuted `autoplay` is blocked by every browser, so the video
      // simply never starts and the document's declaration quietly means
      // nothing. Both attributes are asserted, so removing either fails here —
      // which is how this assertion was verified, by observing it red against a
      // renderer that emitted `autoplay` alone.
      { Name = "Display/Media (video autoplay NEVER renders without muted)"
        Node =
          Fuaran.mediaSpec
              "mva"
              { Defaults.media with
                  Src = Binding.Static(Some "/ambient.mp4")
                  Label = TextSource.Literal "Ambient loop"
                  Controls = false
                  Loop = true
                  Kind = MediaKind.Video(true, None) }
        Expected = [ "autoplay=\"true\""; "muted=\"true\""; "loop=\"true\"" ] }

      { Name = "Display/Media (video poster — the second URL through the same floor)"
        Node =
          Fuaran.mediaSpec
              "mvp"
              { Defaults.media with
                  Src = Binding.Static(Some "/walkthrough.mp4")
                  Label = TextSource.Literal "Studio walkthrough"
                  Kind = MediaKind.Video(false, Some(Binding.Static(Some "/walkthrough-poster.jpg"))) }
        Expected = [ "poster=\"/walkthrough-poster.jpg\"" ] }

      // The Audio arm has NO autoplay pathway in the type, so the only way this
      // fixture could grow one is a renderer inventing it. Asserting the
      // element and the class is what pins that `<audio>` is emitted rather
      // than a `<video>` with a different class — a mistake a class-only
      // assertion would pass.
      { Name = "Display/Media (audio — its own element, and no autoplay anywhere)"
        Node =
          Fuaran.mediaSpec
              "ma"
              { Defaults.media with
                  Src = Binding.Static(Some "/commentary.mp3")
                  Label = TextSource.Literal "Curator's commentary"
                  Kind = MediaKind.Audio }
        Expected =
          [ "<audio"
            "class=\"fuaran-media fuaran-media-audio\""
            // The apostrophe is deliberate: the label reaches an ATTRIBUTE, so
            // the entity-encoded form is what pins that it goes through the
            // engine's escape rather than being written raw.
            "aria-label=\"Curator&apos;s commentary\""
            "controls=\"true\"" ] }

      { Name = "Display/List"
        Node =
          Fuaran.listSpec
              "lst"
              { Defaults.list with
                  Items = [ TextSource.Literal "a" ]
                  Ordered = true }
        Expected = [ "fuaran-list"; "fuaran-list-ordered"; "fuaran-list-item"; "<ol"; "<li" ] }

      { Name = "Display/Divider (Phase 3159 — promoted out of BoxRole.Separator)"
        Node = Fuaran.divider "dv"
        Expected = [ "fuaran-divider"; "fuaran-divider-horizontal"; "<hr" ] }

      // The overlay render-fidelity contract (Phase 289): the overlay is ALWAYS
      // in the SSR HTML (no portal); role/aria + body classes are pinned so the
      // client hydration finds the identical structure (no mismatch).
      { Name = "Display/Toast (overlay contract)"
        Node =
          Fuaran.toast
              "ts"
              { Defaults.toast with
                  Message = TextSource.Literal "Saved"
                  Open = Binding.Static(Some true) }
          |> Node.withTone ToneVariant.Info
        Expected =
          [ "fuaran-toast"
            "fuaran-toast-info"
            "role=\"status\""
            "aria-live=\"polite\""
            "fuaran-toast-message"
            "fuaran-toast-dismiss" ] }

      { Name = "Layout/Modal (overlay contract)"
        Node =
          Fuaran.modal
              "md"
              { Defaults.modal<obj> with
                  Heading = Some(TextSource.Literal "Confirm")
                  Open = Binding.Static(Some true)
                  Children = [ leaf "a" ] }
        Expected =
          [ "fuaran-modal-overlay"
            "fuaran-modal-dialog"
            "role=\"dialog\""
            "aria-modal=\"true\""
            "fuaran-modal-heading"
            "fuaran-modal-dismiss"
            "fuaran-modal-body" ] }

      { Name = "Layout/ScrollArea (overflow contract)"
        Node =
          Fuaran.scrollArea
              "sc"
              { Defaults.scrollArea<obj> with
                  Children = [ leaf "a" ]
                  MaxHeight = Some 200 }
        Expected =
          [ "fuaran-scrollarea"
            "fuaran-scrollarea-vertical"
            "tabindex=\"0\""
            "max-height" ] }

      // Phase 290/293 — deterministic-render contract: the parity output is the
      // bare escaped <pre><code> / source fallback; highlighting + KaTeX are
      // client-only enhancements outside this comparison.
      { Name = "Display/CodeBlock (deterministic <pre><code>)"
        Node = Fuaran.codeBlock "cb" "fsharp" "let x = 1"
        Expected =
          [ "fuaran-codeblock"
            "data-language=\"fsharp\""
            "fuaran-codeblock-pre"
            "fuaran-codeblock-code"
            "language-fsharp"
            "<pre"
            "<code"
            "fuaran-codeblock-copy" ] }

      // Phase 1854 — the deterministic highlighting tier: a language with a
      // grammar emits the shared tokeniser's class-only spans (byte-identical
      // to the client renderer via `CodeHighlight.highlight`), marked
      // `data-highlighted="deterministic"`; a language without one keeps the
      // escaped text exactly, with no marker. The exact inner bytes are pinned.
      { Name = "Display/CodeBlock highlighted (Phase 1854, F#)"
        Node = Fuaran.codeBlock "cbh" "fsharp" "let x = 1"
        Expected =
          [ "<code class=\"fuaran-codeblock-code language-fsharp\" data-highlighted=\"deterministic\"><span class=\"tok-kw\">let</span> x <span class=\"tok-op\">=</span> <span class=\"tok-num\">1</span></code>" ] }

      { Name = "Display/CodeBlock highlighted (Phase 1854, F* multi-line comment)"
        Node =
          Fuaran.codeBlock
              "cbf"
              "fstar"
              "(* a
 b *)
val f : nat"
        Expected =
          [ "data-language=\"fstar\""
            "<code class=\"fuaran-codeblock-code language-fstar\" data-highlighted=\"deterministic\"><span class=\"tok-com\">(* a</span>
<span class=\"tok-com\"> b *)</span>
<span class=\"tok-kw\">val</span> f <span class=\"tok-op\">:</span> <span class=\"tok-ty\">nat</span></code>" ] }

      { Name = "Display/CodeBlock unhighlighted (Phase 1854, no grammar)"
        Node = Fuaran.codeBlock "cbp" "python" "if a < b: pass"
        Expected = [ "<code class=\"fuaran-codeblock-code language-python\">if a &lt; b: pass</code>" ] }

      // Phase 658 — the deterministic Math output is now native MathML for the
      // closed subset (real superscripts, no JS), and the raw-source span only
      // for out-of-subset input. Both variants carry `data-fuaran-math-src` (the
      // KaTeX enhancement's retargeted source). See docs/MATH-DEGRADATION.md.
      { Name = "Display/Math in-subset (deterministic native MathML)"
        Node = Fuaran.math "mth" "x^2 + y^2"
        Expected =
          [ "fuaran-math"
            "fuaran-math-block"
            "data-math-display=\"block\""
            "data-fuaran-math-src=\"x^2 + y^2\""
            "<math xmlns=\"http://www.w3.org/1998/Math/MathML\" display=\"block\">"
            "<msup><mi>x</mi><mn>2</mn></msup>"
            "<mo>+</mo>" ] }

      { Name = "Display/Math out-of-subset (deterministic source fallback)"
        Node = Fuaran.math "mth2" "\\sqrt{2}"
        Expected =
          [ "fuaran-math"
            "fuaran-math-block"
            "fuaran-math-source"
            "data-math-display=\"block\""
            "data-fuaran-math-src=" ] }

      // Phase 1853 — the widened subset (logic, relations, named terms) renders as
      // native MathML through the same shared builder; the whole body is pinned
      // byte-for-byte (design-doc fixture rows 21 and 27/29/30).
      { Name = "Display/Math in-subset (Phase 1853 quantified statement)"
        Node = Fuaran.math "mth3" "\\forall x.\\ x \\in S \\Rightarrow f(x) \\le c"
        Expected =
          [ "fuaran-math"
            "fuaran-math-block"
            "data-math-display=\"block\""
            "<math xmlns=\"http://www.w3.org/1998/Math/MathML\" display=\"block\"><mo>∀</mo><mi>x</mi><mo>.</mo><mspace width=\"0.3333em\"></mspace><mi>x</mi><mo>∈</mo><mi>S</mi><mo>⇒</mo><mi>f</mi><mrow><mo>(</mo><mi>x</mi><mo>)</mo></mrow><mo>≤</mo><mi>c</mi></math>" ] }

      { Name = "Display/Math in-subset (Phase 1853 pre-escaped \\lt and named terms)"
        Node =
          Fuaran.mathSpec
              "mth4"
              { Source = "\\mathit{unregistered\\_refused}(k) \\lt \\mathrm{Dom} \\subset \\text{Keys}"
                Display = MathDisplay.Inline }
        Expected =
          [ "fuaran-math"
            "fuaran-math-inline"
            "data-math-display=\"inline\""
            "<math xmlns=\"http://www.w3.org/1998/Math/MathML\" display=\"inline\"><mi mathvariant=\"italic\">unregistered_refused</mi><mrow><mo>(</mo><mi>k</mi><mo>)</mo></mrow><mo>&lt;</mo><mi mathvariant=\"normal\">Dom</mi><mo>⊂</mo><mtext>Keys</mtext></math>" ] }

      // Phase 525 — the Drawing primitive renders first-party inline SVG,
      // static-geometry so SSR emits the full drawing (not a placeholder), with
      // `role="img"` + `<title>` (R3 a11y) and the parity-locked `fuaran-drawing*`
      // classes.
      { Name = "Display/Drawing (inline SVG + a11y)"
        Node =
          Fuaran.drawingSpec
              "dr"
              { Defaults.drawing with
                  ViewBox =
                      { MinX = 0.0
                        MinY = 0.0
                        Width = 100.0
                        Height = 50.0 }
                  Shapes =
                      [ Shape.Rectangle(10.0, 10.0, 30.0, 20.0, Option.None, Defaults.drawStyle)
                        Shape.Label(50.0, 40.0, TextSource.Literal "Q1", Defaults.drawStyle) ]
                  Title = Some(TextSource.Literal "Bars")
                  Description = Some(TextSource.Literal "A tiny bar drawing") }
        Expected =
          [ "fuaran-drawing"
            "fuaran-drawing-rect"
            "fuaran-drawing-label"
            "role=\"img\""
            "<svg"
            "<rect"
            "<text"
            "<title"
            "<desc" ] }

      // Phase 812 — protected email link: wrapper + protected classes present,
      // and the href begins with the entity-encoded "mailto:" prefix
      // (&#109;… = 'm'); the plaintext-absence lock is the dedicated test
      // below (the fixture vocabulary only asserts presence).
      { Name = "Display/LinkProtectedEmail"
        Node = Fuaran.emailLink "plk" "user@example.com" "user@example.com"
        Expected =
          [ "fuaran-link-protected-wrap"
            "fuaran-link fuaran-link-protected"
            "&#109;&#97;&#105;&#108;&#116;&#111;&#58;" ] } ]

// ─── Phase 958 — the corpus half of the class+ARIA lock ─────────────────────
//
//  Everything above is hand-built in this repo, so the lock measures the
//  reference host against the reference host's own idea of the vocabulary. The
//  Phase 955 accessibility-trait family is the shared oracle, and it is what
//  this corpus was blind to: no fixture here carries an `Accessibility` trait
//  at all, so the ARIA half of "class+ARIA parity" was pinned only against
//  nodes this file authored.
//
//  The corpus is a sibling checkout, so its absence degrades to a SKIP — a
//  missing input is a statement about the checkout, not about the code (the
//  `ScalarSsrParityTests` posture, and for the reason recorded there: bound at
//  module level, a `failwith` throws in the type initializer and takes the
//  whole assembly down).

let private tryCorpusRoot () : string option = Fuaran.Tests.CorpusRoot.tryFind () // Phase 1647 — the ONE resolver

let private corpusRoot = tryCorpusRoot ()

let private corpusDir () : string =
    match corpusRoot with
    | Some r -> r
    | None ->
        skiptest
            "wire-format-fixtures/ not found walking up from the test assembly — the Phase 955 a11y family needs the workspace checkout (skipped in a bare single-repo clone or a worktree elsewhere)"

let private decodeFixture (name: string) : Node<obj> =
    let json =
        System.IO.File.ReadAllText(System.IO.Path.Combine(corpusDir (), "nodes", name + ".json"))

    match Fuaran.UI.Ops.JsonDecode.decodeNodeObj json with
    | Ok node -> node
    | Error e -> failwithf "decode failed for %s: %A" name e

/// The node's own wrapper open tag, located by its ADDRESS rather than by the
/// markup's first `>`.
///
/// An `Image` node emits a `<link rel="preload">` AHEAD of its wrapper, so a
/// first-`>` slice returns the preload tag — which carries no projection at
/// all, which means every "must not have leaked onto the wrapper" assertion on
/// that fixture would pass vacuously. That was measured on the sibling tier
/// (Phase 956) rather than reasoned, and it applies here identically.
let private wrapperTagOf (id: string) (html: string) =
    let at =
        html.IndexOf($"data-fuaran-node-id=\"{id}\"", System.StringComparison.Ordinal)

    if at < 0 then
        failwithf "no wrapper carrying the node address %s in: %s" id html

    let from = html.Substring(html.LastIndexOf('<', at))
    from.Substring(0, from.IndexOf('>') + 1)

/// An element's own open tag — everything from `<tag` up to its first `>`.
let private openTagOf (tag: string) (html: string) =
    let from = html.Substring(html.IndexOf("<" + tag, System.StringComparison.Ordinal))
    from.Substring(0, from.IndexOf('>') + 1)

/// One trait-bearing fixture: which element must carry the projection.
/// `None` = the wrapper `<div>`; `Some tag` = the semantic element the kind
/// body renders, under D4.
type private A11yFixture =
    { Fixture: string
      Element: string option }

let private a11yFixtures =
    [ { Fixture = "a11y-wrapper-all-slots"
        Element = None }
      { Fixture = "a11y-wrapper-state-bound"
        Element = None }
      { Fixture = "a11y-alert-assertive"
        Element = None }
      { Fixture = "a11y-link-labelled"
        Element = Some "a" }
      { Fixture = "a11y-button-named"
        Element = Some "button" }
      { Fixture = "a11y-image-decorative"
        Element = Some "img" } ]

[<Tests>]
let ssrParityTests =
    testList
        "SSR parity corpus"
        [ // The shared-spine lock: the server's outer wrapper class equals the
          // shared Core `Theme.nodeClassName` the client renderer also uses, so a
          // change to the shared class vocabulary is caught for BOTH tiers.
          test "every fixture's outer wrapper uses the shared Theme.nodeClassName" {
              for f in fixtures do
                  let html = renderHtml BindingResolver.empty f.Node

                  let expectedOuter =
                      Theme.nodeClassName f.Node.Kind (f.Node.Style |> Option.defaultValue Fuaran.UI.Defaults.style)

                  Expect.isTrue
                      (contains (sprintf "class=\"%s\"" expectedOuter) html)
                      (sprintf "%s: outer wrapper must be the shared Theme.nodeClassName" f.Name)
          }

          // The golden body-vocabulary lock: the server emits the canonical
          // per-kind classes + ARIA. A class-name change in the server renderer
          // fails here.
          test "every fixture's server HTML carries its golden class+ARIA tokens" {
              for f in fixtures do
                  let html = renderHtml BindingResolver.empty f.Node

                  for token in f.Expected do
                      Expect.isTrue
                          (contains token html)
                          (sprintf "%s: expected token '%s' in server HTML" f.Name token)
          }

          // ── Phase 1076 — the two NEGATIVE media claims ────────────────────
          //
          // The fixture vocabulary above asserts presence only, so it cannot
          // state either of this kind's actual safety properties. Both are
          // absences, and an absence is exactly what a corpus of substring
          // expectations is blind to.
          test "an Audio node emits no autoplay pathway of any kind" {
              let html =
                  renderHtml
                      BindingResolver.empty
                      (Fuaran.mediaSpec
                          "ma-neg"
                          { Defaults.media with
                              Src = Binding.Static(Some "/commentary.mp3")
                              Label = TextSource.Literal "Commentary"
                              Kind = MediaKind.Audio })

              Expect.isFalse (contains "autoplay" html) "an <audio> must never carry an autoplay attribute"
              Expect.isFalse (contains "muted" html) "an <audio> has no autoplay, so it has nothing to mute"
          }

          // A video that does NOT declare autoplay must not carry `muted`
          // either. The pairing runs one way: muted is what makes autoplay
          // honest, and emitting it unasked would silence a video the reader
          // pressed play on.
          test "a video without autoplay carries neither attribute" {
              let html =
                  renderHtml
                      BindingResolver.empty
                      (Fuaran.mediaSpec
                          "mv-neg"
                          { Defaults.media with
                              Src = Binding.Static(Some "/walkthrough.mp4")
                              Label = TextSource.Literal "Walkthrough" })

              Expect.isFalse (contains "autoplay" html) "autoplay is not declared, so it must not be emitted"

              Expect.isFalse
                  (contains "muted" html)
                  "muted rides autoplay; unasked, it silences a video the reader started"
          }

          // ── Phase 951 — WHERE the projection lands ────────────────────────
          //
          // The fixture vocabulary above asserts PRESENCE, so it cannot tell a
          // `role="link"` on the wrapper from one on the anchor — which is
          // exactly the defect D4 fixes. These tests split the emitted HTML at
          // the wrapper's own `>` and assert against each element separately,
          // so the lock is placement-sensitive rather than presence-sensitive.
          let a11yNode (node: Node<obj>) =
              node
              |> Node.withAccessibility (
                  Some
                      { Defaults.Accessibility.empty with
                          Role = Some AriaRole.Link
                          Label = Some(Binding.Static(Some "Home")) }
              )
              |> Node.withExtraAttribute "aria-current" "page"
              |> Node.withExtraAttribute "data-test-hook" "nav"

          /// The wrapper's own open tag — everything up to its first `>`.
          let wrapperTag (html: string) =
              html.Substring(0, html.IndexOf('>') + 1)

          test "Link — the a11y projection and aria-* extras land on the <a>, not the wrapper (Phase 951)" {
              let html =
                  renderHtml BindingResolver.empty (a11yNode (Fuaran.link "lk" "/home" "Home"))

              let wrapper = wrapperTag html

              Expect.isFalse (contains "role=" wrapper) "role must not sit on the wrapper div"
              Expect.isFalse (contains "aria-label" wrapper) "aria-label must not sit on the wrapper div"
              Expect.isFalse (contains "aria-current" wrapper) "an aria-* extra must not sit on the wrapper div"

              // The data-* half is ADDRESSING and stays with data-fuaran-node-id.
              Expect.isTrue (contains "data-test-hook=\"nav\"" wrapper) "a data-* extra stays on the wrapper div"
              Expect.isTrue (contains "data-fuaran-node-id=\"lk\"" wrapper) "the node address stays on the wrapper div"

              let anchor = html.Substring(html.IndexOf("<a "))
              let anchorTag = anchor.Substring(0, anchor.IndexOf('>') + 1)

              Expect.isTrue (contains "role=\"link\"" anchorTag) "role lands on the anchor"
              Expect.isTrue (contains "aria-label=\"Home\"" anchorTag) "aria-label lands on the anchor"
              Expect.isTrue (contains "aria-current=\"page\"" anchorTag) "the aria-* extra follows the projection"
              Expect.isFalse (contains "data-test-hook" anchorTag) "a data-* extra does not follow the projection"
          }

          test "Button — the a11y projection lands on the <button> (Phase 951)" {
              let node =
                  a11yNode (
                      Fuaran.button
                          "btn"
                          { Defaults.button<obj> with
                              Label = TextSource.Literal "Go" }
                  )

              let html = renderHtml BindingResolver.empty node
              Expect.isFalse (contains "aria-label" (wrapperTag html)) "aria-label must not sit on the wrapper div"

              let btn = html.Substring(html.IndexOf("<button"))
              let btnTag = btn.Substring(0, btn.IndexOf('>') + 1)
              Expect.isTrue (contains "aria-label=\"Home\"" btnTag) "aria-label lands on the button"
              Expect.isTrue (contains "aria-current=\"page\"" btnTag) "the aria-* extra follows the projection"
          }

          test "Image — the a11y projection lands on the <img> (Phase 951)" {
              let node =
                  a11yNode (
                      Fuaran.imageSpec
                          "img"
                          { Defaults.image with
                              Src = Binding.Static(Some "/a.png")
                              Alt = TextSource.Literal "Alt" }
                  )

              let html = renderHtml BindingResolver.empty node
              Expect.isFalse (contains "aria-label" (wrapperTag html)) "aria-label must not sit on the wrapper div"

              let img = html.Substring(html.IndexOf("<img"))
              Expect.isTrue (contains "aria-label=\"Home\"" img) "aria-label lands on the img"
          }

          // The other half of the rule: a kind whose body is NOT the semantic
          // element keeps the whole projection — a11y AND both halves of the
          // extras — on the wrapper, in the pre-951 order.
          test "a non-forwarding kind keeps the whole projection on the wrapper (Phase 951)" {
              let html = renderHtml BindingResolver.empty (a11yNode (Fuaran.markdown "md" "x"))
              let wrapper = wrapperTag html

              Expect.isTrue (contains "role=\"link\"" wrapper) "role stays on the wrapper for a non-forwarding kind"
              Expect.isTrue (contains "aria-label=\"Home\"" wrapper) "aria-label stays on the wrapper"
              Expect.isTrue (contains "aria-current=\"page\"" wrapper) "an aria-* extra stays on the wrapper"
              Expect.isTrue (contains "data-test-hook=\"nav\"" wrapper) "a data-* extra stays on the wrapper"
          }

          // The protected-email Link variant: an entity-encoded opaque anchor
          // string, so the projection lands on the wrap <span> — the only
          // element that arm owns in BOTH tiers (D4's stated limit). Pinned so
          // the limit is a recorded behaviour rather than an accident.
          test "protected-email Link — the projection lands on the wrap span (Phase 951)" {
              let html =
                  renderHtml BindingResolver.empty (a11yNode (Fuaran.emailLink "plk" "u@e.com" "u@e.com"))

              Expect.isFalse (contains "aria-label" (wrapperTag html)) "aria-label must not sit on the wrapper div"

              let span = html.Substring(html.IndexOf("<span"))
              let spanTag = span.Substring(0, span.IndexOf('>') + 1)
              Expect.isTrue (contains "aria-label=\"Home\"" spanTag) "aria-label lands on the wrap span"
          }

          // -- Phase 1112 -- the node-level tooltip trait ---------------------
          //
          // The trait's whole visible contract is placement, and placement is
          // exactly what a presence-sensitive assertion cannot see -- so these
          // reuse the `wrapperTag` split above. What is being locked, in one
          // sentence: THE ELEMENT THAT CARRIES `aria-describedby` IS THE ELEMENT
          // THAT TAKES FOCUS. A description on an element the keyboard never
          // lands on is announced on no interaction at all.

          test "tooltip - the hint is a CHILD of the wrapper, so it is hoverable (Phase 1112)" {
              // WCAG 1.4.13's hoverable + persistent halves are structural here,
              // not behavioural: the pointer travelling from the node onto the
              // hint never leaves the wrapper, so the `:hover` that revealed it
              // still holds. Emitting the hint as a SIBLING of the wrapper would
              // pass every containment assertion and fail the criterion.
              let html =
                  renderHtml
                      BindingResolver.empty
                      (Fuaran.markdown "md" "Body"
                       |> Node.withTooltip (TextSource.Literal "Updated nightly."))

              Expect.isTrue (contains "class=\"fuaran-tooltip\"" html) "the hint element is emitted"
              Expect.isTrue (contains "role=\"tooltip\"" html) "the hint declares its role"
              Expect.isTrue (contains "id=\"md-tooltip\"" html) "the hint id is derived from the node id"
              Expect.isTrue (contains "fuaran-has-tooltip" (wrapperTag html)) "the wrapper is the hover target"

              // The hint opens AFTER the wrapper's own tag, which is both the
              // reading order and what makes it a child rather than a peer.
              Expect.isTrue
                  (html.IndexOf("fuaran-tooltip") > html.IndexOf(">"))
                  "the hint is inside the wrapper, not beside it"
          }

          test "tooltip - a non-forwarding kind takes describedby AND the focus stop on the wrapper (Phase 1112)" {
              let html =
                  renderHtml
                      BindingResolver.empty
                      (Fuaran.markdown "md" "Body"
                       |> Node.withTooltip (TextSource.Literal "Updated nightly."))

              let wrapper = wrapperTag html

              Expect.isTrue (contains "aria-describedby=\"md-tooltip\"" wrapper) "the wrapper is described"

              Expect.isTrue
                  (contains "tabindex=\"0\"" wrapper)
                  "and the wrapper takes the focus stop, or the hint is pointer-only (WCAG 2.1.1)"
          }

          test "tooltip - a forwarding kind takes describedby on its semantic element and NO wrapper stop (Phase 1112)" {
              let html =
                  renderHtml
                      BindingResolver.empty
                      (Fuaran.button
                          "btn"
                          { Defaults.button<obj> with
                              Label = TextSource.Literal "Go" }
                       |> Node.withTooltip (TextSource.Literal "Runs the export."))

              let wrapper = wrapperTag html

              Expect.isFalse (contains "aria-describedby" wrapper) "the description must not sit on the wrapper"

              Expect.isFalse
                  (contains "tabindex" wrapper)
                  "and the wrapper must not add a second focus stop in front of the button"

              let btn = html.Substring(html.IndexOf("<button"))
              let btnTag = btn.Substring(0, btn.IndexOf('>') + 1)

              Expect.isTrue
                  (contains "aria-describedby=\"btn-tooltip\"" btnTag)
                  "the description rides the element the keyboard lands on"
          }

          test "tooltip - Image forwards its projection but takes the WRAPPER pair (Phase 1112)" {
              // The case that shows the rule is not simply `forwardsToSemanticElement`:
              // `<img>` takes no focus, so a description on it would be announced on
              // no interaction, and the pair has to move to the wrapper together.
              let html =
                  renderHtml
                      BindingResolver.empty
                      (Fuaran.imageSpec
                          "img"
                          { Defaults.image with
                              Src = Binding.Static(Some "/a.png")
                              Alt = TextSource.Literal "Alt" }
                       |> Node.withTooltip (TextSource.Literal "Captured in 1908."))

              let wrapper = wrapperTag html

              Expect.isTrue (contains "aria-describedby=\"img-tooltip\"" wrapper) "the wrapper is described"
              Expect.isTrue (contains "tabindex=\"0\"" wrapper) "and takes the focus stop with it"

              let img = html.Substring(html.IndexOf("<img"))
              Expect.isFalse (contains "aria-describedby" img) "the img is not the described element"
          }

          test "tooltip - an existing describedBy is MERGED, never replaced (Phase 1112)" {
              // `aria-describedby` is an ID LIST. A node that declares a description
              // node AND carries a hint has said two things, and dropping either is
              // silent -- nothing on the page shows which one survived.
              let node =
                  Fuaran.markdown "md" "Body"
                  |> Node.withAccessibility (
                      Some
                          { Defaults.Accessibility.empty with
                              DescribedBy = Some "note-1" }
                  )
                  |> Node.withTooltip (TextSource.Literal "Updated nightly.")

              let wrapper = wrapperTag (renderHtml BindingResolver.empty node)

              Expect.isTrue
                  (contains "aria-describedby=\"note-1 md-tooltip\"" wrapper)
                  "both ids are carried, declaration first"
          }

          test "tooltip - an EMPTY hint emits no element, no class, no describedby (Phase 1112)" {
              // FUARAN118 reports the declaration; the renderer must not advertise a
              // description that is not there. A wrapper class and a describedby
              // pointing at an element that was never emitted is worse than silence.
              let html =
                  renderHtml
                      BindingResolver.empty
                      (Fuaran.markdown "md" "Body" |> Node.withTooltip (TextSource.Literal "   "))

              Expect.isFalse (contains "fuaran-tooltip" html) "no hint element"
              Expect.isFalse (contains "fuaran-has-tooltip" html) "no hover-target class"
              Expect.isFalse (contains "aria-describedby" html) "and nothing pointing at the element that is not there"
          }

          test "tooltip - a node with no trait is byte-unchanged (Phase 1112)" {
              // The trait is on EVERY node, so the absent case is the one that must
              // not move: a wrapper that gained a class or an attribute here would
              // rewrite every fixture in the corpus.
              let html = renderHtml BindingResolver.empty (Fuaran.markdown "md" "Body")

              Expect.isFalse (contains "tooltip" html) "an absent trait emits nothing at all"
              Expect.isFalse (contains "tabindex" html) "and adds no focus stop"
          }

          // ── Phase 958 — the trait fixtures join the class+ARIA lock ───────
          //
          // Two halves, matching this corpus's own two halves.
          //
          //  CLASS. The shared-spine assertion at the top of this list runs
          //  over hand-built nodes; here it runs over the shared corpus, so a
          //  change to the `Theme.nodeClassName` vocabulary is caught against
          //  the fixtures every host answers to rather than only against nodes
          //  this file authored.
          //
          //  ARIA. Not containment but BYTE-AGREEMENT. The Feliz CLIENT
          //  renderer cannot render to an HTML string on .NET, so the client
          //  side is the exact shared function its wrapper dispatches through
          //  (`Accessibility.accessibilityAttributes`, fed into `prop.custom`);
          //  the pairs are then formatted the way `ViewBuilder.buildElement`
          //  formats an attribute (` key="value"`, in prop order) and the whole
          //  run asserted as a CONTIGUOUS substring of the carrying element's
          //  open tag. Containment of each pair separately — what the sibling
          //  legs assert — cannot see a reordering, a duplicate emission, or a
          //  slot that migrated to a different element within the same tag;
          //  the contiguous run can.
          //
          //  The escaping caveat is deliberate and bounded: `Interop.mkAttr`
          //  escapes the VALUE, so a fixture whose label carried `<`, `&` or a
          //  quote would need the expectation escaped too. None of the Phase
          //  955 family does, and a new one that did would fail here loudly
          //  rather than silently weaken the assertion.
          for f in a11yFixtures do
              test $"{f.Fixture} — the corpus fixture's class + ARIA agree byte-for-byte, on the right element" {
                  let node = decodeFixture f.Fixture
                  let html = renderHtml BindingResolver.empty node
                  let wrapper = wrapperTagOf node.Id html

                  // ── CLASS: the shared spine, over the shared corpus.
                  let expectedClass =
                      Theme.nodeClassName node.Kind (node.Style |> Option.defaultValue Fuaran.UI.Defaults.style)

                  Expect.isTrue
                      (contains $"class=\"{expectedClass}\"" wrapper)
                      $"{f.Fixture}: the wrapper class must be the shared Theme.nodeClassName — got: {wrapper}"

                  // ── ARIA: the client's projection, byte-for-byte, on the
                  // element D4 routes it to.
                  let projected =
                      Accessibility.accessibilityAttributes BindingResolver.empty node.Accessibility

                  Expect.isNonEmpty
                      projected
                      $"{f.Fixture}: a trait-bearing fixture whose projection is empty would make every assertion below vacuous"

                  let expectedRun =
                      projected |> List.map (fun (k, v) -> $" {k}=\"{v}\"") |> String.concat ""

                  let carrier =
                      match f.Element with
                      | None -> wrapper
                      | Some tag -> openTagOf tag html

                  Expect.isTrue
                      (contains expectedRun carrier)
                      $"{f.Fixture}: the server must emit the client's projection verbatim and in order — wanted '{expectedRun}' in: {carrier}"

                  // A forwarding kind must not leave any of it behind.
                  match f.Element with
                  | None -> ()
                  | Some _ ->
                      for (attr, _) in projected do
                          Expect.isFalse
                              (contains attr wrapper)
                              $"{f.Fixture}: {attr} leaked onto the wrapper — got: {wrapper}"

                  // The wrapper keeps the node's ADDRESS whichever element
                  // carries the projection.
                  Expect.isTrue
                      (contains $"data-fuaran-node-id=\"{node.Id}\"" wrapper)
                      $"{f.Fixture}: the wrapper must keep the node address — got: {wrapper}"
              }

          // A table-driven leg that silently enumerated nothing would be a lock
          // that locked nothing.
          test "the a11y corpus leg covers the full Phase 955 node family" {
              Expect.equal (List.length a11yFixtures) 6 "the Phase 955 node family is six fixtures"
          }

          // Guard that the lock actually bites: a token NOT in the vocabulary
          // must be absent (proves contains-assertions aren't vacuously true).
          test "the parity lock is not vacuous — a bogus class is absent" {
              let html = renderHtml BindingResolver.empty (Fuaran.link "lk" "/x" "X")
              Expect.isFalse (contains "fuaran-not-a-real-class" html) "a non-existent class must not appear"
          }

          // Phase 812 — the protected-email absence lock: the address must not
          // appear in plaintext ANYWHERE in the emitted document (href or
          // text). The entity-encoded anchor still decodes to a working
          // mailto: with JavaScript disabled.
          test "protected email link emits no plaintext address" {
              let html =
                  renderHtml BindingResolver.empty (Fuaran.emailLink "plk" "user@example.com" "user@example.com")

              Expect.isFalse (contains "user@example.com" html) "plaintext address must be absent"
              Expect.isFalse (contains "mailto:" html) "plaintext mailto: prefix must be absent"
              Expect.isTrue (contains "&#117;&#115;&#101;&#114;&#64;" html) "entity-encoded address must be present"
          }

          test "an unprotected mailto link still emits the plain anchor" {
              let html =
                  renderHtml BindingResolver.empty (Fuaran.link "lk" "mailto:user@example.com" "Email us")

              Expect.isTrue (contains "href=\"mailto:user@example.com\"" html) "plain mailto anchor unchanged"
              Expect.isFalse (contains "fuaran-link-protected" html) "protected classes absent"
          }

          // Phase 877 — CSR/SSR parity for a rotated `Label`.
          //
          // Both renderers reach the drawing through the SAME shared emitter:
          // `Fuaran.UI.Renderer/Render.fs` and `Fuaran.UI.Renderer.Server/Render.fs`
          // each wrap `DrawingSvg.render ctx.Sources (renderText ctx) spec` in a
          // `dangerouslySetInnerHTML` div, so the SVG payload is identical by
          // construction rather than by two literals kept in step. What is NOT
          // free — and is what this pins — is that the server tier splices that
          // payload through VERBATIM: an escape, a re-serialisation, or an
          // attribute-reordering pass anywhere in the SSR path would silently
          // desynchronise the two tiers, and `transform="rotate(…)"` is exactly
          // the kind of attribute such a pass mangles (parentheses + spaces).
          //
          // This is the strongest parity assertion expressible on .NET — the
          // Feliz client renderer produces an opaque `ReactElement` with no
          // string projection (see this file's header), so a byte-level
          // client-vs-server diff cannot be written here at all.
          test "rotated Label — the SSR payload is the shared emitter's bytes verbatim (Phase 877)" {
              let rotatedSpec =
                  { Defaults.drawing with
                      ViewBox =
                          { MinX = 0.0
                            MinY = 0.0
                            Width = 100.0
                            Height = 50.0 }
                      Shapes =
                          [ Shape.Label(
                                50.0,
                                40.0,
                                TextSource.Literal "Q1",
                                { Defaults.drawStyle with
                                    TextAnchor = Some TextAnchor.Middle
                                    Rotation = Some -30.0 }
                            ) ]
                      Title = Some(TextSource.Literal "Tilted") }

              let node = Fuaran.drawingSpec "dr-rot" rotatedSpec

              // The shared emitter's own output — the exact string the CLIENT
              // renderer hands to `dangerouslySetInnerHTML`.
              let shared =
                  DrawingSvg.render
                      BindingResolver.empty
                      (fun t ->
                          match t with
                          | TextSource.Literal s -> s
                          | _ -> "?")
                      rotatedSpec

              let html = renderHtml BindingResolver.empty node

              Expect.isTrue
                  (contains "transform=\"rotate(-30 50 40)\"" shared)
                  "the shared emitter rotates about the label anchor"

              Expect.isTrue (contains shared html) "server HTML embeds the shared SVG payload byte-for-byte"
          }

          // Phase 883 — the same parity argument as the rotation test above, on
          // the seam most likely to break it. A tip is XML TEXT CONTENT inside a
          // `<title>` CHILD, so the SSR path has two extra chances to interfere
          // that an attribute did not: a re-escaping pass would double-encode
          // `&amp;` into `&amp;amp;` (silently — the page still renders, the tooltip
          // just reads wrong), and a well-meaning "tidy the markup" pass would
          // re-close the now-open `<rect>` differently from the client.
          test "tipped marks — the SSR payload is the shared emitter's bytes verbatim (Phase 883)" {
              let tippedSpec =
                  { Defaults.drawing with
                      ViewBox =
                          { MinX = 0.0
                            MinY = 0.0
                            Width = 100.0
                            Height = 50.0 }
                      Shapes =
                          [ Shape.Rectangle(
                                10.0,
                                10.0,
                                20.0,
                                30.0,
                                Option.None,
                                { Defaults.drawStyle with
                                    Tip = Some(TextSource.Literal "revenue · R&D · 1,234") }
                            ) ]
                      Title = Some(TextSource.Literal "Tipped") }

              let node = Fuaran.drawingSpec "dr-tip" tippedSpec

              let shared =
                  DrawingSvg.render
                      BindingResolver.empty
                      (fun t ->
                          match t with
                          | TextSource.Literal s -> s
                          | _ -> "?")
                      tippedSpec

              let html = renderHtml BindingResolver.empty node

              Expect.isTrue
                  (contains "><title>revenue · R&amp;D · 1,234</title></rect>" shared)
                  "the shared emitter opens the rect and closes it around the title"

              Expect.isTrue (contains shared html) "server HTML embeds the shared SVG payload byte-for-byte"

              Expect.isFalse (contains "&amp;amp;" html) "the SSR path does not re-escape the already-escaped tip"
          }

          // ── Phase 643 — the provenance option, with the option ON ──────────
          //
          // The same parity argument as the two tests above, on the seam that
          // makes it matter most. The `<metadata>` payload is an
          // entity-escaped canonical JSON document — which is to say it is
          // MOSTLY `&quot;` — so it is the single densest concentration of
          // pre-escaped text this renderer ever emits. A re-escaping pass
          // anywhere in the SSR path turns every `&quot;` into `&amp;quot;`,
          // the recovery unescape then yields `&quot;` where a `"` belonged,
          // and the embedded document stops being JSON. Nothing about the page
          // looks wrong; the artefact simply stops being recoverable, which is
          // the one property the option exists to provide.
          //
          // What this pins, therefore, is BOTH halves of the option: that the
          // installed scope reaches the server arm at all (an arm holding its
          // own `DrawingSvg.render` call would emit the un-stamped bytes and
          // the `contains` would fail), and that the payload it splices is the
          // shared emitter's bytes VERBATIM.
          test "chart provenance — the SSR payload is the shared emitter's bytes verbatim, option ON (Phase 643)" {
              let rows: Map<string, obj> list =
                  [ Map.ofList [ "quarter", box "Q1 & <b>"; "revenue", box 120.0 ]
                    Map.ofList [ "quarter", box "Q2"; "revenue", box 90.5 ] ]

              let spec: ChartSpec<obj> =
                  { Defaults.chart with
                      Kind = ChartKind.Bar
                      Source = Binding.Static(Some(rows :> Map<string, obj> seq))
                      XField = "quarter"
                      YFields = [ "revenue" ]
                      Title = Some(TextSource.Literal "Revenue & \"growth\"") }

              let node = Fuaran.chart "ch-prov" spec

              let textOf t =
                  match t with
                  | TextSource.Literal s -> s
                  | _ -> "?"

              try
                  // OFF (the shipped default) — the SSR bytes are the pre-643
                  // bytes, so nothing about an ordinary page render moved.
                  Fuaran.UI.Charts.clearChartProvenance ()
                  let offHtml = renderHtml BindingResolver.empty node

                  Expect.isFalse (contains "<metadata" offHtml) "an un-opted-in SSR chart carries no provenance"

                  // ON — the shared emitter's own output, i.e. the exact string
                  // the CLIENT arm hands to `dangerouslySetInnerHTML`.
                  Fuaran.UI.Charts.installChartProvenance Fuaran.UI.Charts.ChartProvenance.SpecAndData

                  let shared = Fuaran.UI.Charts.renderSvg BindingResolver.empty textOf spec rows

                  let onHtml = renderHtml BindingResolver.empty node

                  Expect.isTrue
                      (contains "<metadata data-fuaran-provenance=\"v1\">" shared)
                      "the shared emitter stamps the drawing when the scope is installed"

                  // Phase 2776 — with the data table on (the default), the drawing
                  // names its table's disclosure in `aria-details`, on both tiers
                  // (`ElementPlan.VisPlan.chart`); every other byte is the shared
                  // emitter's.
                  Expect.isTrue
                      (contains (DrawingSvg.withDetails (Accessibility.chartTableId "ch-prov") shared) onHtml)
                      "server HTML embeds the shared self-describing SVG payload byte-for-byte"

                  Expect.isFalse
                      (contains "&amp;quot;" onHtml)
                      "the SSR path does not re-escape the already-escaped provenance document"

                  // And the artefact the SERVER produced — not a separately
                  // rendered string — recovers.
                  match Fuaran.UI.Charts.tryRecover onHtml with
                  | Error e -> failtestf "the SSR-emitted artefact must recover, but: %s" e
                  | Ok recovered ->
                      Expect.equal
                          recovered.SpecJson
                          (Fuaran.UI.Charts.specWireJson spec)
                          "recovered from the server's own HTML, byte-identical"

                      Expect.equal
                          recovered.Stamp
                          (Fuaran.UI.Charts.stampOf spec (Some rows))
                          "carrying the derived stamp"
              finally
                  // Process-global: leaving it installed would change what every
                  // later test in this assembly renders.
                  Fuaran.UI.Charts.clearChartProvenance ()
          }

          // ── Phase 2068 — a render DECLARES its provenance scope ──────────────
          //
          // The scope above is the process default. A host serving more than one
          // policy from one process cannot install per request (two renders
          // would race on the global), so a render declares its own on its
          // context. What this pins: the declaration reaches the server arm and
          // decides the stamp in both directions. It neither installs nor reads
          // the process default, which is the point: it holds whatever a test
          // running beside it has installed.
          test "chart provenance — a render's declared scope decides the stamp, whatever is installed (Phase 2068)" {
              let rows: Map<string, obj> list =
                  [ Map.ofList [ "quarter", box "Q1"; "revenue", box 120.0 ]
                    Map.ofList [ "quarter", box "Q2"; "revenue", box 90.5 ] ]

              let spec: ChartSpec<obj> =
                  { Defaults.chart with
                      Kind = ChartKind.Bar
                      Source = Binding.Static(Some(rows :> Map<string, obj> seq))
                      XField = "quarter"
                      YFields = [ "revenue" ] }

              let node = Fuaran.chart "ch-declared" spec
              let contains (needle: string) (haystack: string) = haystack.Contains needle

              let declared scope =
                  Render.renderWithChartProvenance scope Registry.empty BindingResolver.empty node

              Expect.isTrue
                  (contains
                      "<metadata data-fuaran-provenance=\"v1\">"
                      (declared Fuaran.UI.Charts.ChartProvenance.SpecAndData))
                  "a declared stamping scope stamps"

              Expect.isFalse
                  (contains "<metadata" (declared Fuaran.UI.Charts.ChartProvenance.Off))
                  "a declared Off does not"
          }

          // ── Phase 1078 — the caption ──────────────────────────────────────
          //
          // The acceptance criterion for this phase is a NEGATIVE: an
          // uncaptioned image must emit exactly what it emitted before the
          // field existed. Asserting merely that `<figure` is absent would
          // pass on a renderer that wrapped in a `<span>` instead, so this
          // pins the WHOLE emission byte-for-byte. The literal below is the
          // pre-phase output — the `None` branch returns the `<img>`
          // expression untouched, so there is nothing between this string and
          // the shape that shipped.
          //
          // The assertion is on the TAIL rather than the whole string on
          // purpose: the wrapper's own class list belongs to the shared
          // `Theme.nodeClassName` vocabulary, which other phases legitimately
          // move and which the first test in this list already locks. Pinning
          // it twice would make this test fail for reasons that have nothing
          // to do with captions. What the tail pins is exactly this arm's
          // claim — the `<img>`'s own bytes, its position as the wrapper's
          // immediate child, and that nothing at all follows it.
          test "an uncaptioned image emits the bare <img> — this arm's emission, byte for byte" {
              let node =
                  Fuaran.imageSpec
                      "imgb"
                      { Defaults.image with
                          Src = Binding.Static(Some "/a.png")
                          Alt = TextSource.Literal "Alt" }

              let html = renderHtml BindingResolver.empty node

              Expect.isTrue
                  (html.EndsWith(
                      "><img class=\"fuaran-image\" src=\"/a.png\" alt=\"Alt\"></div>",
                      System.StringComparison.Ordinal
                  ))
                  (sprintf "an uncaptioned image emits no wrapper element of any kind — got %s" html)
          }

          // The caption is a `TextSource`, not a string, and this is the test
          // that makes that load-bearing rather than incidental: the `I18n`
          // case must reach the `<figcaption>` through the SAME `renderText`
          // every other text slot uses — placeholder substitution included.
          // A host that special-cased captions would pass the literal fixture
          // above and fail here.
          test "a caption resolves through TextSource — the I18n case, args and all" {
              let sources =
                  { BindingResolver.empty with
                      I18n = Map.ofList [ "gallery.caption.harbour", "Le port au lever du jour ({year})" ] }

              let node =
                  Fuaran.imageSpec
                      "imgi"
                      { Defaults.image with
                          Src = Binding.Static(Some "/harbour.jpg")
                          Alt = TextSource.Literal "Fishing boats moored at first light"
                          Caption =
                              Some(
                                  TextSource.I18n(
                                      "gallery.caption.harbour",
                                      Map.ofList [ "year", Binding.Static(Some(Fuaran.Core.JInt 1908)) ]
                                  )
                              ) }

              let html = renderHtml sources node

              Expect.isTrue
                  (contains
                      "<figcaption class=\"fuaran-image-figure-caption\">Le port au lever du jour (1908)</figcaption>"
                      html)
                  "the I18n caption resolves through the catalog with its args substituted"
          }

          // ── Phase 1080 — the srcSet ───────────────────────────────────────
          //
          // The sanitisation proof, and the one test this phase most needed to
          // exist. `srcset` is a list of URLs the browser fetches with NO user
          // act, which is the exact class the render-time URL floor exists for
          // — so a slot that routed only the primary `src` through it would be
          // a documented way around the one rule this node has.
          //
          // The assertion is deliberately in TWO parts, because either alone
          // is passable by a broken renderer. That the dangerous URL is absent
          // would pass on a renderer that neutered it to the refusal URL and
          // served it anyway; that the refusal URL is absent would pass on one
          // that emitted the `javascript:` URL raw. Together they say the only
          // thing worth saying: the candidate is GONE, and what remains is the
          // safe one at its own descriptor.
          test "every srcSet candidate passes the URL floor — a javascript: entry is dropped, not neutered" {
              let node =
                  Fuaran.imageSpec
                      "imgx"
                      { Defaults.image with
                          Src = Binding.Static(Some "/harbour.jpg")
                          Alt = TextSource.Literal "Harbour"
                          SrcSet =
                              [ { Src = Binding.Static(Some "/harbour-400.jpg")
                                  Width = 400 }
                                { Src = Binding.Static(Some "javascript:alert(1)")
                                  Width = 800 } ] }

              let html = renderHtml BindingResolver.empty node

              Expect.isFalse (contains "javascript:" html) "no srcSet candidate carries a javascript: URL"

              Expect.isFalse
                  (contains "fuaran-egress-refused 800w" html)
                  "a refused candidate is dropped from the list, not neutered into it"

              Expect.isTrue
                  (contains "srcset=\"/harbour-400.jpg 400w\"" html)
                  (sprintf "the surviving candidate is emitted alone, at its own descriptor — got %s" html)
          }

          // An empty `srcSet` emits NEITHER attribute. The byte pin above
          // ("an uncaptioned image emits the bare <img>") already forbids any
          // addition to that emission, so this test is the readable statement
          // of the same fact rather than a second guard — and it names the two
          // attributes, so a failure says which one leaked.
          test "an image with no srcSet candidates emits neither srcset nor sizes" {
              let node =
                  Fuaran.imageSpec
                      "imgn"
                      { Defaults.image with
                          Src = Binding.Static(Some "/a.png")
                          Alt = TextSource.Literal "Alt" }

              let html = renderHtml BindingResolver.empty node

              Expect.isFalse (contains "srcset" html) "no srcset attribute on an image with no candidates"

              Expect.isFalse
                  (contains "sizes=" html)
                  "no sizes attribute either — it describes a list that is not there"
          }

          // ── Phase 1079 — the expansion affordance ─────────────────────────
          //
          // The negative half, and the one this phase most needed. An
          // `expandable` image whose `src` the egress floor REFUSED must emit
          // no anchor: the `<img>`'s `src` collapses to the refusal URL because
          // an `<img>` must have one, but an anchor has no such obligation, and
          // `<a href="about:blank">` is precisely the dead control the design
          // exists to avoid. The image itself still renders, carrying its
          // refusal marker — the reader is simply not offered an expansion that
          // could not work.
          //
          // The assertion is in three parts, because each alone is passable by
          // a different broken renderer: that no anchor was emitted (a renderer
          // wrapping the refusal URL would fail it), that the marker attribute
          // is absent too (one that dropped the `<a>` but left the data
          // attribute on the `<img>` would leave an enhancement tier a target
          // with no href), and that the image and its refusal marker are still
          // there (one that dropped the whole node would pass the first two and
          // silently lose the picture).
          test "an expandable image whose src is refused emits no anchor at all" {
              let node =
                  Fuaran.imageSpec
                      "imgxr"
                      { Defaults.image with
                          Src = Binding.Static(Some "javascript:alert(1)")
                          Alt = TextSource.Literal "Harbour"
                          Expandable = true }

              let html = renderHtml BindingResolver.empty node

              Expect.isFalse (contains "<a " html) "no anchor is emitted around a refused source"

              Expect.isFalse
                  (contains "data-fuaran-expandable" html)
                  "and no expansion marker either — an enhancement must not find a target with no link"

              Expect.isTrue
                  (contains "fuaran-egress-refused" html)
                  (sprintf "the image itself still renders, carrying its refusal marker — got %s" html)
          }

          // The composition claim, stated as one byte pin because the ORDER is
          // the claim. `srcSet` candidates are renditions of the THUMBNAIL and
          // ride the `<img>`; the anchor's `href` is the primary `src`, the
          // FULL asset. A renderer that put the smallest candidate behind the
          // link would satisfy every class assertion in this file and defeat
          // the entire feature — the reader would click a thumbnail and be
          // shown a thumbnail.
          test "expandable + srcSet — the candidates ride the img, the full asset rides the href" {
              let node =
                  Fuaran.imageSpec
                      "imges"
                      { Defaults.image with
                          Src = Binding.Static(Some "/harbour.jpg")
                          Alt = TextSource.Literal "Harbour"
                          Expandable = true
                          SrcSet =
                              [ { Src = Binding.Static(Some "/harbour-400.jpg")
                                  Width = 400 } ] }

              let html = renderHtml BindingResolver.empty node

              Expect.isTrue
                  (contains "href=\"/harbour.jpg\"" html)
                  "the anchor points at the primary src — the full asset, never a candidate"

              Expect.isFalse
                  (contains "href=\"/harbour-400.jpg\"" html)
                  "a srcSet candidate never becomes the expansion target"

              Expect.isTrue
                  (contains "srcset=\"/harbour-400.jpg 400w\"" html)
                  (sprintf "the candidate list stays on the <img> inside the anchor — got %s" html)
          }

          // The icon-contract lock: the icon NAME rides the `data-icon`
          // attribute of an EMPTY hook element and must never appear as
          // visible text content anywhere in the HTML.
          test "icon names ride data-icon and never leak as text content" {
              for f in fixtures do
                  let html = renderHtml BindingResolver.empty f.Node

                  for token in f.Expected do
                      if token.StartsWith("data-icon=\"", System.StringComparison.Ordinal) then
                          let name = token.Substring("data-icon=\"".Length).TrimEnd('"')

                          Expect.isFalse
                              (contains (sprintf ">%s<" name) html)
                              (sprintf "%s: icon name '%s' must not appear as text content" f.Name name)
          }

          // Phase 3206 — the narrow-screen fact sits in the layout class, so it
          // is the same whether the template rides an inline style or, under a
          // strict content policy, a generated class; and a grid or masonry from
          // a count above one states nothing.
          test "a grid's and a masonry's narrow-screen fact is identical inline and under Strict CSP" {
              let children = [ leaf "a"; leaf "b" ]

              let cases =
                  [ "declared",
                    Fuaran.gridLayoutTemplated
                        "g-decl"
                        "200px 1fr 200px"
                        { Defaults.gridLayout<obj> with
                            Children = children },
                    Some "fuaran-layout-grid fuaran-layout-grid-declared"
                    "declared, headed",
                    Fuaran.box
                        "g-decl-h"
                        { Defaults.box<obj> with
                            Layout = BoxLayout.Grid(3, Some "repeat(auto-fit, minmax(150px, 1fr))", Option.None)
                            Heading = Some(TextSource.Literal "H")
                            Children = children },
                    Some "fuaran-card-body fuaran-layout-grid fuaran-layout-grid-declared"
                    "a count of one",
                    Fuaran.gridLayout
                        "g-one"
                        { Defaults.gridLayout<obj> with
                            Cols = 1
                            Children = children },
                    Some "fuaran-layout-grid fuaran-layout-grid-single"
                    "a count of three",
                    Fuaran.gridLayout
                        "g-three"
                        { Defaults.gridLayout<obj> with
                            Cols = 3
                            Children = children },
                    None
                    "a masonry of one",
                    Fuaran.masonryLayout
                        "m-one"
                        { Defaults.masonryLayout<obj> with
                            Cols = 1
                            Children = children },
                    Some "fuaran-layout-masonry fuaran-layout-masonry-single"
                    "a masonry of three",
                    Fuaran.masonryLayout
                        "m-three"
                        { Defaults.masonryLayout<obj> with
                            Cols = 3
                            Children = children },
                    None ]

              let facts (html: string) =
                  [ "fuaran-layout-grid-declared"
                    "fuaran-layout-grid-single"
                    "fuaran-layout-masonry-single" ]
                  |> List.filter (fun c -> contains c html)

              for name, node, expected in cases do
                  let inlineHtml = renderHtml BindingResolver.empty node

                  let strictHtml =
                      Render.renderWithCsp (Csp.Strict "n0nce") Registry.empty BindingResolver.empty node

                  Expect.isFalse (strictHtml.Contains(" style=\"")) (name + ": strict mode emits no inline style")
                  Expect.equal (facts strictHtml) (facts inlineHtml) (name + ": the same fact in both modes")

                  match expected with
                  | Some cls ->
                      Expect.stringContains inlineHtml cls (name + ": inline mode states the fact")
                      Expect.stringContains strictHtml cls (name + ": strict mode states the fact")
                  | None -> Expect.isEmpty (facts inlineHtml) (name + ": a count above one states nothing")
          } ]

// ─── Phase 2885 — a Custom node's wrapper ───────────────────────────────────
//
//  When a `Custom` node declares exposed ids, or its registered renderer's body
//  renders past an ADVISORY hash mismatch, the body is wrapped; otherwise it is
//  not. The server always wrapped and the client never did, so a page hydrating
//  the server's markup met a `div` the client did not build. Both renderers now
//  emit the wrapper `RenderParity.customWrapperAttributes` decides. This is the
//  server's half, pinned in bytes: the client's half is
//  `tests/fable-render/CustomWrapperTests.fs`, on a mounted DOM, since on .NET
//  the client's elements do not build. The two halves compare against the one
//  definition, and the goldens below fix what that definition emits.

let private gaugeBody = "<span class=\"gauge-face\"></span>"

let private gaugeRegistry (registeredHash: string option) =
    let render =
        fun (_: Map<string, Fuaran.Core.JVal>) -> Markup.element "span" [ "class", "gauge-face" ] []

    match registeredHash with
    | Some h -> Registry.empty |> Registry.registerWithHash "widgets" "gauge" h render
    | None -> Registry.empty |> Registry.register "widgets" "gauge" render

let private advisoryHash (h: string) : ContentHash =
    { Algorithm = "SHA256"
      Hash = h
      Strictness = HashStrictness.AdvisoryWarning }

let private gauge (id: string) (contentHash: ContentHash option) (exposed: string list) : Node<obj> =
    Fuaran.custom id "widgets" "gauge" Map.empty contentHash (exposed |> List.map NodeId)

/// The markup inside a node's own wrapper: everything after its open tag.
let private insideNodeWrapper (id: string) (html: string) : string =
    let tag = wrapperTagOf id html
    html.Substring(html.IndexOf(tag, System.StringComparison.Ordinal) + tag.Length)

/// The wrapper the shared definition decides, as the server writes it.
let private sharedWrapper (exposed: string list) (advisory: bool) : string =
    match RenderParity.customWrapperAttributes "widgets" "gauge" exposed advisory with
    | Some attrs -> Markup.toHtml (Markup.element "div" attrs [ Markup.raw gaugeBody ])
    | None -> gaugeBody

/// Render under an installed `AdvisoryWarning` process floor — the only posture
/// in which a mismatch renders rather than refuses — and restore the default.
let private underAdvisoryFloor (render: unit -> string) : string =
    CustomHash.clearCustomHashFloorForTests ()

    try
        CustomHash.installCustomHashFloor HashStrictness.AdvisoryWarning
        render ()
    finally
        CustomHash.clearCustomHashFloorForTests ()

// Sequenced, because the advisory case installs the PROCESS-global hash floor,
// which every other Custom test in this assembly reads at its shipped default.
[<Tests>]
let customWrapperParityTests =
    testSequenced
    <| testList
        "SSR parity — the Custom wrapper (Phase 2885)"
        [ test "declared exposed ids: the body is wrapped in the shared wrapper" {
              let html =
                  Render.renderWith (gaugeRegistry None) BindingResolver.empty (gauge "g1" None [ "needle"; "scale" ])

              let golden =
                  "<div class=\"fuaran-custom-wrapper fuaran-custom-widgets-gauge\" data-fuaran-exposed-node-ids=\"needle scale\">"
                  + gaugeBody
                  + "</div>"

              Expect.equal (sharedWrapper [ "needle"; "scale" ] false) golden "the shared definition emits the golden"

              Expect.isTrue
                  ((insideNodeWrapper "g1" html).StartsWith(golden, System.StringComparison.Ordinal))
                  (sprintf "the node wrapper's first child is the shared wrapper — got %s" html)
          }

          test "an advisory mismatch: the body is wrapped with the advisory marker" {
              let html =
                  underAdvisoryFloor (fun () ->
                      Render.renderWith
                          (gaugeRegistry (Some "registered"))
                          BindingResolver.empty
                          (gauge "g2" (Some(advisoryHash "declared")) []))

              let golden =
                  "<div class=\"fuaran-custom-wrapper fuaran-custom-widgets-gauge\" data-fuaran-custom-hash-mismatch=\"advisory\">"
                  + gaugeBody
                  + "</div>"

              Expect.equal (sharedWrapper [] true) golden "the shared definition emits the golden"

              Expect.isTrue
                  ((insideNodeWrapper "g2" html).StartsWith(golden, System.StringComparison.Ordinal))
                  (sprintf "the drifted body renders inside the marked wrapper — got %s" html)
          }

          test "both: exposed ids first, then the advisory marker, on one wrapper" {
              let html =
                  underAdvisoryFloor (fun () ->
                      Render.renderWith
                          (gaugeRegistry (Some "registered"))
                          BindingResolver.empty
                          (gauge "g3" (Some(advisoryHash "declared")) [ "needle" ]))

              Expect.isTrue
                  ((insideNodeWrapper "g3" html)
                      .StartsWith(sharedWrapper [ "needle" ] true, System.StringComparison.Ordinal))
                  (sprintf "one wrapper carries both — got %s" html)
          }

          test "neither: the body is the node wrapper's own child, unwrapped" {
              let html =
                  Render.renderWith (gaugeRegistry None) BindingResolver.empty (gauge "g4" None [])

              Expect.equal (sharedWrapper [] false) gaugeBody "the shared definition decides no wrapper"

              Expect.isTrue
                  ((insideNodeWrapper "g4" html).StartsWith(gaugeBody, System.StringComparison.Ordinal))
                  (sprintf "the body sits directly in the node wrapper — got %s" html)

              Expect.isFalse (contains "fuaran-custom-wrapper" html) "and no wrapper is emitted"
          }

          test "an unregistered renderer's placeholder is not wrapped, whatever it declares" {
              let html =
                  Render.renderWith Registry.empty BindingResolver.empty (gauge "g5" None [ "needle" ])

              Expect.isFalse (contains "fuaran-custom-wrapper" html) "a placeholder is not a body"
              Expect.isFalse (contains RenderParity.CustomExposedNodeIdsAttribute html) "and carries no exposed ids"
          } ]

// ─── Phase 2897 — a Custom node's failure routes ─────────────────────────────
//
//  An unregistered renderer and a strict content-hash refusal render no body.
//  `RenderParity` plans the element each route emits, for both renderers; the
//  client's half is pinned in `tests/fable-render/CustomWrapperTests.fs`. The
//  goldens below are the server's markup as it shipped before the plans moved,
//  so a change to them is a change to the markup a hydrating client meets.
//
//  The server has no `OnError` seam: the client renders a node's slot in place
//  of a refused body, and the server emits the refusal element there. Each
//  route is taken with and without a slot to pin that.

/// Phase 2917 — the placeholder's bytes are the corpus's (`custom-placeholder/`,
/// emitted from these plans by `CustomPlaceholderCorpusTests`), not a copy here.
let private placeholderGolden () =
    (CustomPlaceholderCorpusTests.vector "plain").Placeholder

/// Phase 2916 — the refusal's text names its reason, a mismatch, and no longer
/// a policy: the element is emitted under the shipped `Enforced` floor too.
let private strictRefusalGolden =
    "<div class=\"fuaran-custom-hash-mismatch fuaran-custom-widgets-gauge\" data-fuaran-custom-hash-mismatch=\"strict\">[fuaran:custom widgets.gauge — content-hash mismatch]</div>"

/// Phase 2916 — the same element for the other refused verdict: a hash the
/// enforcing floor cannot verify. `data-fuaran-custom-hash-mismatch="strict"`
/// classifies the outcome, refused, which both reasons share.
let private unverifiableRefusalGolden =
    "<div class=\"fuaran-custom-hash-mismatch fuaran-custom-widgets-gauge\" data-fuaran-custom-hash-mismatch=\"strict\">[fuaran:custom widgets.gauge — content hash unverifiable under the enforcing floor]</div>"

let private strictHash (algorithm: string) (h: string) : ContentHash =
    { Algorithm = algorithm
      Hash = h
      Strictness = HashStrictness.StrictReplay }

let private withOnError (node: Node<obj>) : Node<obj> =
    node
    |> Node.onError (fun e -> Fuaran.markdown (node.Id + "-refused") ("refused: " + e.Message))

let private startsInside (id: string) (golden: string) (html: string) : unit =
    Expect.isTrue
        ((insideNodeWrapper id html).StartsWith(golden, System.StringComparison.Ordinal))
        (sprintf "the node wrapper's first child is the golden — got %s" html)

[<Tests>]
let customFailureRouteParityTests =
    testList
        "SSR parity — a Custom node's failure routes (Phase 2897)"
        [ test "the shared plans emit the server's goldens" {
              Expect.equal
                  (Markup.toHtml (
                      Markup.textElement
                          "div"
                          (RenderParity.customPlaceholderAttributes "widgets" "gauge")
                          (RenderParity.customPlaceholderText "widgets" "gauge")
                  ))
                  (placeholderGolden ())
                  "the placeholder plan"

              Expect.equal
                  (Markup.toHtml (
                      Markup.textElement
                          "div"
                          (RenderParity.customStrictRefusalAttributes "widgets" "gauge")
                          (RenderParity.customStrictRefusalText
                              "widgets"
                              "gauge"
                              CustomHash.CustomHashOutcome.MismatchStrict)
                  ))
                  strictRefusalGolden
                  "the refusal plan, for a mismatch"

              Expect.equal
                  (Markup.toHtml (
                      Markup.textElement
                          "div"
                          (RenderParity.customStrictRefusalAttributes "widgets" "gauge")
                          (RenderParity.customStrictRefusalText
                              "widgets"
                              "gauge"
                              CustomHash.CustomHashOutcome.Unverifiable)
                  ))
                  unverifiableRefusalGolden
                  "the refusal plan, for a hash the floor cannot verify"
          }

          test "an unregistered renderer: the shared placeholder" {
              Render.renderWith Registry.empty BindingResolver.empty (gauge "u1" None [])
              |> startsInside "u1" (placeholderGolden ())
          }

          test "an unregistered renderer with an OnError slot and a declared hash: still the placeholder" {
              Render.renderWith
                  Registry.empty
                  BindingResolver.empty
                  (withOnError (gauge "u2" (Some(strictHash "SHA256" "declared")) []))
              |> startsInside "u2" (placeholderGolden ())
          }

          test "a strict mismatch: the shared refusal element, and no body" {
              let html =
                  Render.renderWith
                      (gaugeRegistry (Some "registered"))
                      BindingResolver.empty
                      (gauge "s1" (Some(strictHash "SHA256" "declared")) [])

              startsInside "s1" strictRefusalGolden html
              Expect.isFalse (contains gaugeBody html) "the refused renderer does not render"
          }

          test "a strict mismatch with an OnError slot: the refusal element, where the client renders the slot" {
              let html =
                  Render.renderWith
                      (gaugeRegistry (Some "registered"))
                      BindingResolver.empty
                      (withOnError (gauge "s2" (Some(strictHash "SHA256" "declared")) []))

              startsInside "s2" strictRefusalGolden html
              Expect.isFalse (contains "s2-refused" html) "the server renders no slot"
          }

          // The verdict is `CustomHash.classifyForRender`'s, the client's, which
          // compares the algorithm as well as the digest. The registry stores the
          // digest alone, so the server compared that alone and verified a tree
          // naming another algorithm over the same digest.
          test "a declared hash under another algorithm does not verify against the registered digest" {
              let html =
                  Render.renderWith
                      (gaugeRegistry (Some "registered"))
                      BindingResolver.empty
                      (gauge "s3" (Some(strictHash "BLAKE3" "registered")) [])

              startsInside "s3" strictRefusalGolden html
          }

          test "the control: the registered digest under the contract algorithm verifies and renders the body" {
              Render.renderWith
                  (gaugeRegistry (Some "registered"))
                  BindingResolver.empty
                  (gauge "s4" (Some(strictHash "SHA256" "registered")) [])
              |> startsInside "s4" gaugeBody
          } ]

// ─── Phase 2916 — the refusal's reason, and the sanitised per-component class ─
//
//  The refusal element's text named `StrictReplay` whatever refused the hash.
//  The shipped floor is `Enforced`, so a mismatch under it, and a hash it cannot
//  verify, both rendered a text naming a policy that was not in force. The text
//  now names the reason, read from the verdict both renderers already hold.
//
//  The per-component class of the placeholder, the wrapper and the refusal
//  element carried the raw ids, which `Css` requires sanitised: an id holding a
//  space added a class to the element. The plans now sanitise the fragment as
//  `Theme.kindClass` does, so the node wrapper's kind class and its child's
//  per-component class agree; the `data-fuaran-custom-*` attributes and the
//  text keep the raw ids. The client's half is `tests/fable-render/CustomWrapperTests.fs`.
//  The placeholder's sanitising case, kind class included, is the corpus's
//  `custom-placeholder/` family since Phase 2917 (`CustomPlaceholderCorpusTests`).

/// The node's registered renderer under an id that needs sanitising: upper
/// case and a space.
let private faceRegistry (registeredHash: string option) =
    let render =
        fun (_: Map<string, Fuaran.Core.JVal>) -> Markup.element "span" [ "class", "gauge-face" ] []

    match registeredHash with
    | Some h -> Registry.empty |> Registry.registerWithHash "widgets" "Gauge Face" h render
    | None -> Registry.empty |> Registry.register "widgets" "Gauge Face" render

let private face (id: string) (contentHash: ContentHash option) (exposed: string list) : Node<obj> =
    Fuaran.custom id "widgets" "Gauge Face" Map.empty contentHash (exposed |> List.map NodeId)

let private sanitisedWrapperGolden =
    "<div class=\"fuaran-custom-wrapper fuaran-custom-widgets-Gauge-Face\" data-fuaran-exposed-node-ids=\"needle\">"
    + gaugeBody
    + "</div>"

let private sanitisedRefusalGolden =
    "<div class=\"fuaran-custom-hash-mismatch fuaran-custom-widgets-Gauge-Face\" data-fuaran-custom-hash-mismatch=\"strict\">[fuaran:custom widgets.Gauge Face — content-hash mismatch]</div>"

// Sequenced, as the wrapper list is: the first two cases read the shipped
// process floor, which that list replaces while it runs.
[<Tests>]
let customRefusalReasonParityTests =
    testSequenced
    <| testList
        "SSR parity — a Custom refusal names its reason, and its class is sanitised (Phase 2916)"
        [ test "a mismatch under the shipped Enforced floor: the refusal names a mismatch, not StrictReplay" {
              // The tree declares an advisory hash; the shipped floor is
              // `Enforced`, which tightens it, so the mismatch is refused.
              Render.renderWith
                  (gaugeRegistry (Some "registered"))
                  BindingResolver.empty
                  (gauge "r1" (Some(advisoryHash "declared")) [])
              |> startsInside "r1" strictRefusalGolden
          }

          test "a hash the enforcing floor cannot verify: the refusal names it" {
              // The tree declares a hash; the registry recorded none, so the
              // shipped floor cannot verify it.
              let html =
                  Render.renderWith
                      (gaugeRegistry None)
                      BindingResolver.empty
                      (gauge "r2" (Some(advisoryHash "declared")) [])

              startsInside "r2" unverifiableRefusalGolden html
              Expect.isFalse (contains gaugeBody html) "the refused renderer does not render"
          }

          test "an id needing sanitising: the wrapper's class is the sanitised fragment" {
              Render.renderWith (faceRegistry None) BindingResolver.empty (face "f2" None [ "needle" ])
              |> startsInside "f2" sanitisedWrapperGolden
          }

          test "an id needing sanitising: the refusal's class is the sanitised fragment, its text the raw ids" {
              Render.renderWith
                  (faceRegistry (Some "registered"))
                  BindingResolver.empty
                  (face "f3" (Some(strictHash "SHA256" "declared")) [])
              |> startsInside "f3" sanitisedRefusalGolden
          } ]

[<Tests>]
let themeScopeAndEmbedHtmlSsrTests =
    testList
        "SSR — Box ThemeScope scoping, Strict CSP, and Theme.scopeBox (Phase 3179, D80)"
        [ test "unheaded Box with ThemeScope emits deterministic custom properties on the container element only" {
              let scoped =
                  Fuaran.section "scoped-box" [ Fuaran.markdown "inner-md" "Body" ]
                  |> Fuaran.withThemeScope [ "--fuaran-surface-bg", "#f1f5f9"; "--fuaran-color-primary", "#0f766e" ]

              let sibling = Fuaran.section "sibling-box" [ Fuaran.markdown "sib-md" "Other" ]
              let root = Fuaran.section "root-box" [ scoped; sibling ]

              let html = Render.renderWith Registry.empty BindingResolver.empty root

              Expect.stringContains
                  html
                  "--fuaran-color-primary:#0f766e;--fuaran-surface-bg:#f1f5f9"
                  "valid custom properties emitted in sorted order on container"

              // Must not leak onto sibling or parent
              let sibStart = html.IndexOf("data-fuaran-node-id=\"sibling-box\"")
              let sibSlice = html.Substring(sibStart, 120)
              Expect.isFalse (sibSlice.Contains("--fuaran-")) "sibling container has no leaked themeScope vars"
          }

          test "unheaded Flex Box with gap combines themeScope and layout declarations into one style attribute" {
              let box =
                  Fuaran.box
                      "flex-themed"
                      { Defaults.box with
                          Layout = BoxLayout.Flex(Orientation.Vertical, false, Some 12)
                          ThemeScope = Some(Map.ofList [ "--fuaran-color-primary", "#1d4ed8" ])
                          Children = [ Fuaran.markdown "c" "Hello" ] }

              let html = Render.renderWith Registry.empty BindingResolver.empty box

              Expect.stringContains
                  html
                  "style=\"--fuaran-color-primary:#1d4ed8;gap:12px\""
                  "Permissive emits single combined style attribute"
          }

          test "headed Box places ThemeScope on outer role element so header and card-body both inherit" {
              let card =
                  Fuaran.box
                      "card-themed"
                      { Defaults.box with
                          Role = BoxRole.Section
                          Heading = Some(TextSource.Literal "Header")
                          ThemeScope = Some(Map.ofList [ "--fuaran-color-primary", "#7c3aed" ])
                          Children = [ Fuaran.markdown "c" "Body" ] }

              let html = Render.renderWith Registry.empty BindingResolver.empty card
              let headerIdx = html.IndexOf("<header")

              Expect.isGreaterThan headerIdx 0 "headed box emits header"

              let outerPrefix = html.Substring(0, headerIdx)

              Expect.isTrue
                  (outerPrefix.Contains("style=\"--fuaran-color-primary:#7c3aed\""))
                  "outer section tag holds themeScope before <header>"
          }

          test "Strict CSP routes ThemeScope through slot 'theme' with zero inline style attributes" {
              let box =
                  Fuaran.section "strict-theme-box" [ Fuaran.markdown "m" "Strict" ]
                  |> Fuaran.withThemeScope [ "--fuaran-color-primary", "#0f766e" ]

              let html =
                  Render.renderWithCsp (Csp.Strict "n0nce") Registry.empty BindingResolver.empty box

              let expectedClass =
                  Csp.generatedClass "strict-theme-box" "theme" [ "--fuaran-color-primary", "#0f766e" ]

              Expect.isFalse (html.Contains(" style=\"")) "Strict CSP emits no inline style attribute"
              Expect.stringContains html expectedClass "Strict CSP references derived fuaran-csp class"

              Expect.stringContains
                  html
                  ("." + expectedClass + "{--fuaran-color-primary:#0f766e}")
                  "collector emits CSS rule"
          }

          test "defence-in-depth refuses unvalidated invalid themeScope keys/values with refusal attr" {
              let bad =
                  Fuaran.section "bad-theme-box" [ Fuaran.markdown "m" "Bad" ]
                  |> Fuaran.withThemeScope
                      [ "color", "red"
                        "--fuaran-color-primary", "url(https://evil.example/x)"
                        "--fuaran-space-4", "1rem" ]

              let html = Render.renderWith Registry.empty BindingResolver.empty bad

              Expect.stringContains html "--fuaran-space-4:1rem" "valid entry still survives"
              Expect.stringContains html "data-fuaran-css-refused=\"themeScope\"" "refusal attribute emitted"
              Expect.isFalse (html.Contains("evil.example")) "unsafe url() stripped"
          }

          test "Theme.scopeBox attaches full theme custom properties cleanly to a Box" {
              let customTheme =
                  { Defaults.theme with
                      BorderWidth = "2px" }

              let box =
                  Fuaran.section "themed-box" [ Fuaran.markdown "m" "Body" ]
                  |> Theme.scopeBox customTheme

              let html = Render.renderWith Registry.empty BindingResolver.empty box
              Expect.stringContains html "--fuaran-border-width:2px" "Theme.scopeBox propagates overridden Theme token"
          }

          test
              "Phase 3343 — Mount inside Box.themeScope re-anchors typed and arbitrary tokens while standalone Mount stays unchanged" {
              let mkMount (id: string) (scopeId: string) =
                  Fuaran.mount
                      id
                      { ScopeId = scopeId
                        Inputs = None
                        Channel = Fuaran.guestOutChannel
                        Capabilities = []
                        OnBubble = None }

              let standalone = mkMount "m-standalone" "guest-a"
              let standaloneHtml = Render.render BindingResolver.empty standalone

              Expect.isFalse
                  (standaloneHtml.Contains("style="))
                  "standalone Mount without enclosing Box.themeScope emits no inline style"

              let scoped =
                  Fuaran.section "scoped-host" [ mkMount "m-scoped" "guest-b" ]
                  |> Fuaran.withThemeScope [ "--fuaran-surface-bg", "#111827"; "--fuaran-color-primary", "#0f766e" ]

              let html = Render.render BindingResolver.empty scoped
              let mountIdx = html.IndexOf("fuaran-mount-boundary")
              Expect.isGreaterThan mountIdx 0 "mount boundary rendered"
              let mountSlice = html.Substring mountIdx

              Expect.stringContains
                  mountSlice
                  "--fuaran-color-primary:initial"
                  "arbitrary ancestor custom property resets to initial at mount boundary"

              Expect.stringContains
                  mountSlice
                  "--fuaran-surface-bg:var(--fuaran-root-surface-bg, #ffffff)"
                  "typed ancestor token re-anchors via --fuaran-root-* fallback at mount boundary"
          }

          test
              "Phase 3343 — Modal and Popover inside nested Box.themeScope forward merged lexical tokens onto overlay root" {
              let mkMount (id: string) (scopeId: string) =
                  Fuaran.mount
                      id
                      { ScopeId = scopeId
                        Inputs = None
                        Channel = Fuaran.guestOutChannel
                        Capabilities = []
                        OnBubble = None }

              let modalNode =
                  Fuaran.modal
                      "dlg-1"
                      { Defaults.modal with
                          Open = Binding.Static(Some true)
                          Heading = Some(TextSource.Literal "Confirm")
                          Children = [ Fuaran.markdown "t1" "Body" ] }

              let popoverNode =
                  Fuaran.modal
                      "pop-1"
                      { Defaults.modal with
                          Open = Binding.Static(Some true)
                          Modality = ModalityKind.Popover
                          Anchor = Some "btn-1"
                          Children = [ Fuaran.markdown "t2" "Hint" ] }

              let tree =
                  Fuaran.section
                      "outer-scope"
                      [ Fuaran.section "inner-scope" [ modalNode; popoverNode ]
                        |> Fuaran.withThemeScope [ "--fuaran-color-primary", "#be123c" ] ]
                  |> Fuaran.withThemeScope [ "--fuaran-surface-bg", "#111827"; "--fuaran-color-primary", "#0f766e" ]

              let html = Render.render BindingResolver.empty tree
              let modalIdx = html.IndexOf("fuaran-modal-overlay")
              let popIdx = html.IndexOf("fuaran-popover\"")
              Expect.isGreaterThan modalIdx 0 "modal overlay rendered"
              Expect.isGreaterThan popIdx 0 "popover rendered"

              let expectedStyle =
                  "style=\"--fuaran-color-primary:#be123c;--fuaran-surface-bg:#111827\""

              Expect.stringContains
                  (html.Substring(modalIdx, 180))
                  expectedStyle
                  "modal overlay carries merged lexical themeScope"

              Expect.stringContains
                  (html.Substring(popIdx, 180))
                  expectedStyle
                  "popover root carries merged lexical themeScope"

              // Strict CSP routes Box, Modal, Popover, and Mount themeScope with ZERO inline style attributes.
              let strictTree =
                  Fuaran.section "strict-outer" [ modalNode; popoverNode; mkMount "mnt-s" "guest-s" ]
                  |> Fuaran.withThemeScope [ "--fuaran-surface-bg", "#111827"; "--fuaran-color-primary", "#0f766e" ]

              let strictHtml = Render.renderStrict "nonce-3343" BindingResolver.empty strictTree
              Expect.isFalse (strictHtml.Contains("style=\"")) "Strict CSP emits zero inline style attributes"
              Expect.stringContains strictHtml "nonce=\"nonce-3343\"" "Strict CSP emits nonce-bearing style block"

              Expect.stringContains
                  strictHtml
                  "--fuaran-surface-bg:var(--fuaran-root-surface-bg, #ffffff)"
                  "Strict CSP collects mount re-anchor rule"
          } ]
