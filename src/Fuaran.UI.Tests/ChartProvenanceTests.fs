module Fuaran.UI.Tests.ChartProvenanceTests

#nowarn "3261" // `box` on a scalar cell is legitimately nullable here, as in ChartLoweringTests.

// ============================================================================
//  Phase 643 — chart provenance stamp + self-describing SVG.
//
//  Two legs, pinned separately because they fail separately:
//
//    * the STAMP is a pure derivation — same spec + same rows + same lowering
//      version ⇒ the same three strings, on any machine and either runtime. The
//      digests below are pinned as LITERALS rather than recomputed by the test,
//      because a test that recomputes what it asserts is a tautology: it would
//      pass unchanged if the derivation silently swapped its canonicalisation.
//      A literal is what makes a change to the bytes a failure rather than a
//      no-op. Each is paired with a recompute-from-first-principles assertion so
//      a legitimate change tells you what to paste.
//
//    * the ROUND TRIP is spec → SVG → spec, byte-identical. Every such lock
//      here is accompanied by a NON-VACUITY test that perturbs the artefact and
//      observes the lock go red — the assertion "these two strings are equal" is
//      worth nothing until you have seen the case where they are not.
// ============================================================================

open System
open System.IO
open System.Text.RegularExpressions
open Expecto
open Fuaran.UI.Types
open Fuaran.UI
open Fuaran.UI.Renderer
open Fuaran.UI.Charts

// ─── Fixtures ────────────────────────────────────────────────────────────────

/// A row feed with a hostile string in it — the chart lowering feeds series and
/// category strings straight into the emitted markup, and the provenance
/// document carries them a second time, so the escaping leg needs a fixture that
/// actually exercises it rather than a tidy one.
let private rows: Map<string, obj> list =
    [ Map.ofList [ "quarter", box "Q1 <b>"; "revenue", box 120.0 ]
      Map.ofList [ "quarter", box "Q2 & \"co\""; "revenue", box 90.5 ] ]

let private baseSpec: ChartSpec<obj> =
    { Defaults.chart with
        Kind = ChartKind.Bar
        Source = Binding.Static(Some(rows :> Map<string, obj> seq))
        XField = "quarter"
        YFields = [ "revenue" ]
        Title = Some(TextSource.Literal "Revenue & \"growth\" <q> ]]> '") }

/// A spec whose row source is NOT carried inline — the leg whose data cannot be
/// recovered from the spec alone, and which therefore needs the embedded feed.
let private boundSpec: ChartSpec<obj> =
    { baseSpec with
        Source = Binding.State("feed", None) }

let private textOf (t: TextSource) : string =
    match t with
    | TextSource.Literal s -> s
    | _ -> "?"

let private emit (provenance: ChartProvenance) (spec: ChartSpec<obj>) (feed: Map<string, obj> list) : string =
    renderSvgWith provenance BindingResolver.empty textOf spec feed

/// The metadata element's body as it sits in the markup — ESCAPED, before any
/// recovery. Several assertions below are about these bytes specifically.
let private metadataRegion (svg: string) : string option =
    let openTag =
        "<metadata "
        + DrawingSvg.metadataMarkerAttribute
        + "=\""
        + DrawingSvg.metadataDocumentVersion
        + "\">"

    let i = svg.IndexOf(openTag, StringComparison.Ordinal)

    if i < 0 then
        None
    else
        let bodyStart = i + openTag.Length
        let j = svg.IndexOf("</metadata>", bodyStart, StringComparison.Ordinal)

        if j < 0 then
            None
        else
            Some(svg.Substring(bodyStart, j - bodyStart))

// ─── The pinned digests ──────────────────────────────────────────────────────
//
// Regenerating these is the whole point of the paired recompute assertions: a
// change to the canonical encoding, the hash tag lines, or the wire shape of
// `ChartSpec` fails here with the value to paste. It is NOT a licence to paste —
// a moved `specHash` means every previously-emitted artefact's stamp no longer
// re-derives, which is a compatibility event, not a test update.

// **Moved once, deliberately, by Phase 1585** — the one moved-pin event this
// comment anticipates, recorded rather than quietly repasted.
// `ef42e203…d48839` was the hash while `Chart.stacked` was `required` and the
// encoder emitted `"stacked":false` on every chart. 1585 made the member
// omit-at-default, so the canonical bytes of a `stacked = false` spec are one
// member shorter and the digest over them necessarily moves. Every stamp
// emitted before 1585 therefore re-derives against the OLD bytes and not
// against a re-encode from this tier — which is the compatibility event, stated
// here and in `STABILITY.md`'s 0.78.0 entry. A future move without a wire change
// behind it is still the defect this pin exists to catch.
[<Literal>]
let private pinnedSpecHash =
    "sha256:eccf212d667b9e8a47a8a0b7811ba53f4ba40db7d48488304146f4c35e29841a"

[<Literal>]
let private pinnedDataFingerprint =
    "sha256:225e2a7ce30c35a5883408941114523c6a67fa378f5efeaac51448ce81bd81df"

// ─── Renderer-source parity (the "threads identically" leg) ──────────────────

let private rendererSourceDir =
    Path.Combine(AppContext.BaseDirectory, "renderer-sources")

let private rendererSource (tier: string) : string =
    let dir = Path.Combine(rendererSourceDir, tier)

    let files =
        if Directory.Exists dir then
            Directory.GetFiles(dir, "Render*.fs")
            |> Array.filter (fun p ->
                let name = FileInfo(p).Name
                name = "Render.fs" || name.StartsWith("Render.", StringComparison.Ordinal))
            |> Array.sort
        else
            [||]

    if Array.isEmpty files then
        failwithf
            "renderer sources not found under %s — the Fuaran.UI.Tests project copies the renderer sources into its output; check the Content items."
            dir

    files |> Array.map File.ReadAllText |> String.concat "\n"

let private occurrences (needle: string) (haystack: string) : int =
    Regex.Matches(haystack, Regex.Escape needle).Count

[<Tests>]
let tests =
    testList
        "chart provenance (Phase 643)"
        [

          // ══ Stamp derivation ═══════════════════════════════════════════════

          test "specWireJson is the canonical wire encoding of the ChartSpec, not a restatement of it" {
              // The acceptance clause's "an independent re-encoding": this is
              // the encode path the WIRE takes, reached here without going
              // through the provenance module at all.
              let independent =
                  Fuaran.Core.Canonical.write
                      Fuaran.Core.Rendering.CrossHost
                      (Fuaran.UI.Generated.encodeNodeKindJson (NodeKind.Chart baseSpec))

              Expect.equal (specWireJson baseSpec) independent "the stamped spec bytes are the wire's own bytes"
          }

          test "specHash is sha256 over those bytes, and matches its pin" {
              let recomputed = "sha256:" + Fuaran.Core.Hash.sha256Hex (specWireJson baseSpec)

              Expect.equal (specHashOf baseSpec) recomputed "the hash is taken over the canonical spec JSON"
              Expect.equal (specHashOf baseSpec) pinnedSpecHash "the spec hash has not moved"
          }

          test "the stamp is deterministic" {
              Expect.equal (stampOf baseSpec (Some rows)) (stampOf baseSpec (Some rows)) "same inputs, same stamp"
          }

          test "a changed wire field moves the spec hash" {
              let altered =
                  { baseSpec with
                      YFields = [ "revenue"; "cost" ] }

              Expect.notEqual
                  (specHashOf altered)
                  (specHashOf baseSpec)
                  "a spec that differs on the wire must not stamp alike"
          }

          test "a no-typed-feed source stamps `opaque`, honestly" {
              Expect.equal (dataFingerprintOf None) "opaque" "the absent-feed answer is a value, not an omission"

              Expect.equal
                  (stampOf boundSpec None).DataFingerprint
                  opaqueDataFingerprint
                  "the stamp carries it through unchanged"
          }

          test "the data fingerprint matches its pin, and covers the encoded feed" {
              let recomputed =
                  [ "fuaran-chart-data:v1"
                    "schema=" + String.Join(",", schemaColumns rows)
                    "rows=" + dataWireJson rows ]
                  |> String.concat "\n"
                  |> Fuaran.Core.Hash.sha256Hex
                  |> fun h -> "sha256:" + h

              Expect.equal (dataFingerprintOf (Some rows)) recomputed "the digest is over the tagged schema+content"

              Expect.equal (dataFingerprintOf (Some rows)) pinnedDataFingerprint "the data fingerprint has not moved"
          }

          // The two-leg justification, made falsifiable. A content-only hash
          // would pass the second of these and FAIL the first — which is
          // precisely why the schema line exists.
          test "a renamed column moves the fingerprint even when every value is unchanged" {
              let renamed =
                  rows
                  |> List.map (fun r ->
                      r
                      |> Map.toList
                      |> List.map (fun (k, v) -> (if k = "quarter" then "period" else k), v)
                      |> Map.ofList)

              Expect.notEqual
                  (dataFingerprintOf (Some renamed))
                  (dataFingerprintOf (Some rows))
                  "the schema leg is load-bearing"
          }

          test "a changed value moves the fingerprint" {
              let edited =
                  rows
                  |> List.mapi (fun i r -> if i = 0 then Map.add "revenue" (box 121.0) r else r)

              Expect.notEqual
                  (dataFingerprintOf (Some edited))
                  (dataFingerprintOf (Some rows))
                  "the content leg is load-bearing"
          }

          test "row ORDER is data — reordering the feed moves the fingerprint" {
              Expect.notEqual
                  (dataFingerprintOf (Some(List.rev rows)))
                  (dataFingerprintOf (Some rows))
                  "a bar chart's category order is part of the picture, so it is part of the fingerprint"
          }

          test "the lowering version rides the stamp" {
              Expect.equal (stampOf baseSpec (Some rows)).LoweringVersion loweringVersion "verbatim"
          }

          // ══ Emission ═══════════════════════════════════════════════════════

          test "Off emits the pre-643 bytes exactly" {
              let withOption = emit ChartProvenance.Off baseSpec rows
              let pre643 = DrawingSvg.render BindingResolver.empty textOf (lower baseSpec rows)

              Expect.equal withOption pre643 "an un-opted-in render is byte-identical to the drawing emitter's output"
              Expect.isFalse (withOption.Contains "<metadata") "and carries no metadata element at all"
          }

          test "SpecOnly embeds the spec and the stamp, and no data" {
              let svg = emit ChartProvenance.SpecOnly baseSpec rows

              Expect.isSome (metadataRegion svg) "the metadata element is present"

              match tryRecover svg with
              | Error e -> failtestf "recovery failed: %s" e
              | Ok recovered ->
                  Expect.equal recovered.SpecJson (specWireJson baseSpec) "the spec is recoverable"
                  Expect.isNone recovered.DataJson "SpecOnly carries no row feed"
                  Expect.equal recovered.Stamp (stampOf baseSpec (Some rows)) "the stamp is the derived one"
          }

          test "SpecAndData additionally embeds the resolved feed" {
              let svg = emit ChartProvenance.SpecAndData boundSpec rows

              match tryRecover svg with
              | Error e -> failtestf "recovery failed: %s" e
              | Ok recovered ->
                  Expect.equal recovered.SpecJson (specWireJson boundSpec) "the spec is recoverable"
                  Expect.equal recovered.DataJson (Some(dataWireJson rows)) "the row feed is recoverable"
          }

          // ══ Escaping ═══════════════════════════════════════════════════════

          test "the embedded document is XML-escaped — and the fixture proves the escape did work" {
              let svg = emit ChartProvenance.SpecAndData baseSpec rows
              let raw = provenanceDocument ChartProvenance.SpecAndData baseSpec rows |> Option.get

              // NON-VACUITY: the unescaped document really does contain the
              // characters that would break the markup. Without this the
              // assertion below is satisfied by any harmless input.
              Expect.isTrue (raw.Contains "<") "the fixture's document contains a raw '<'"
              Expect.isTrue (raw.Contains "&") "the fixture's document contains a raw '&'"
              Expect.isTrue (raw.Contains "]]>") "the fixture's document contains the CDATA terminator"

              match metadataRegion svg with
              | None -> failtest "no metadata element"
              | Some region ->
                  Expect.isFalse (region.Contains "<") "no raw '<' survives into the markup"
                  Expect.isFalse (region.Contains ">") "no raw '>' survives into the markup"
                  Expect.isTrue (region.Contains "&lt;") "it is entity-escaped rather than dropped"
                  Expect.equal (DrawingSvg.unescape region) raw "and unescapes back to the original document"
          }

          test "unescape is the exact inverse of escape, including the &amp;-first case" {
              // The case a replace-per-entity implementation gets wrong: a
              // LITERAL `&lt;` in the source must not decode to `<`.
              for original in [ "&lt;"; "a & b"; "<tag>"; "\"q\" 'q'"; "&amp;gt;"; "]]>"; "" ] do
                  Expect.equal (DrawingSvg.unescape (DrawingSvg.escape original)) original ("round-trips: " + original)
          }

          // ══ Round trip ═════════════════════════════════════════════════════

          test "spec → SVG → spec is byte-identical" {
              let svg = emit ChartProvenance.SpecOnly baseSpec rows

              match tryRecover svg with
              | Error e -> failtestf "recovery failed: %s" e
              | Ok recovered ->
                  Expect.equal
                      recovered.SpecJson
                      (specWireJson baseSpec)
                      "the recovered spec JSON is byte-for-byte the encoding that produced the artefact"
          }

          // The probe. Without this, "equal" above is a claim no one has seen
          // fail — and a recovery helper that returned its own re-encode of the
          // fixture would satisfy it forever.
          test "the round-trip lock is NOT vacuous — a perturbed artefact fails it" {
              let svg = emit ChartProvenance.SpecOnly baseSpec rows

              // Perturb the EMBEDDED document, leaving the markup well-formed:
              // rename the plotted x field inside the metadata only.
              let perturbed =
                  svg.Replace("&quot;xField&quot;:&quot;quarter&quot;", "&quot;xField&quot;:&quot;period&quot;")

              Expect.notEqual perturbed svg "the perturbation actually changed the artefact"

              match tryRecover perturbed with
              | Error e -> failtestf "the perturbed artefact should still parse, but: %s" e
              | Ok recovered ->
                  Expect.notEqual
                      recovered.SpecJson
                      (specWireJson baseSpec)
                      "a changed embedded spec is observed as changed"

                  Expect.notEqual
                      ("sha256:" + Fuaran.Core.Hash.sha256Hex recovered.SpecJson)
                      recovered.Stamp.SpecHash
                      "and the carried stamp no longer re-derives from the carried spec"
          }

          test "recovery names its failures rather than throwing" {
              let plain = DrawingSvg.render BindingResolver.empty textOf (lower baseSpec rows)

              match tryRecover plain with
              | Ok _ -> failtest "a plain drawing must not recover"
              | Error e -> Expect.stringContains e "no provenance metadata" "the absence is named"

              let svg = emit ChartProvenance.SpecOnly baseSpec rows

              let truncated =
                  svg.Substring(0, svg.IndexOf("</metadata>", StringComparison.Ordinal))

              match tryRecover truncated with
              | Ok _ -> failtest "a truncated metadata element must not yield a partial document"
              | Error e -> Expect.stringContains e "no provenance metadata" "a prefix is not a document"

              let foreign =
                  svg.Replace(DrawingSvg.metadataMarkerAttribute, "data-someone-elses-metadata")

              match tryRecover foreign with
              | Ok _ -> failtest "a foreign metadata element must not be read as ours"
              | Error _ -> ()
          }

          // ══ Size guard ═════════════════════════════════════════════════════

          test "an embedded feed rides the output budget — and spec-only is the documented retry" {
              // `boundSpec`'s source is a State binding, so the SPEC carries no
              // rows and the two scopes differ by the whole feed — which is the
              // case the flag exists for.
              let bigFeed =
                  [ for i in 1..400 ->
                        Map.ofList
                            [ "quarter", box ("category-with-a-long-name-" + string i)
                              "revenue", box (float i) ] ]

              let drawing = lower boundSpec bigFeed
              let specOnlyDoc = provenanceDocument ChartProvenance.SpecOnly boundSpec bigFeed
              let bothDoc = provenanceDocument ChartProvenance.SpecAndData boundSpec bigFeed

              let render doc =
                  DrawingSvg.renderWithMetadata doc BindingResolver.empty textOf drawing

              // The ceiling is derived from the two EMITTED lengths rather than
              // from the documents' own: the payload is entity-escaped on the
              // way in (a JSON document is mostly quotes, and `"` costs six
              // characters), so reasoning about the raw document lengths
              // understates the emission by a multiple. That mis-estimate is
              // exactly what this test caught when it was written the other way.
              let specOnlyLen = (render specOnlyDoc).Length
              let bothLen = (render bothDoc).Length

              Expect.isGreaterThan bothLen specOnlyLen "the fixture's feed genuinely enlarges the emission"

              let limit = (specOnlyLen + bothLen) / 2

              Expect.isGreaterThan limit specOnlyLen "the ceiling sits strictly above spec-only"
              Expect.isLessThan limit bothLen "and strictly below spec+data"

              match DrawingSvg.tryRenderWithMetadataAndLimit limit bothDoc BindingResolver.empty textOf drawing with
              | Ok _ -> failtest "spec+data should have exceeded the ceiling for this fixture"
              | Error(DrawingSvg.OutputTooLarge l) -> Expect.equal l limit "the breached ceiling is reported"

              match DrawingSvg.tryRenderWithMetadataAndLimit limit specOnlyDoc BindingResolver.empty textOf drawing with
              | Error _ -> failtest "spec-only must fit where spec+data did not — that IS the guard"
              | Ok svg -> Expect.isTrue (svg.Contains "<metadata") "and it still carries the stamp"
          }

          test "a refused lowering carries no stamp" {
              // The stamp describes the picture the lowering drew. A refusal
              // drawing is not that picture.
              let tooManySeries =
                  { baseSpec with
                      YFields = [ for i in 1..64 -> "y" + string i ] }

              let svg = emit ChartProvenance.SpecAndData tooManySeries rows

              Expect.isFalse (svg.Contains "<metadata") "a refusal is unstamped"
              Expect.isTrue (svg.Contains "Chart not rendered") "and still says why it is empty"
          }

          // ══ SSR / CSR parity ═══════════════════════════════════════════════

          test "both renderer tiers reach a chart's SVG through the SAME entry point" {
              // The strongest parity statement expressible on .NET: the
              // client renderer produces an opaque `RenderedElement` with no string
              // projection, so a byte diff cannot be written here. What CAN be
              // pinned is that neither tier has its own emission path — and
              // that is what makes the provenance option thread identically by
              // construction rather than by two call sites kept in step.
              //
              // The call is matched with its whitespace collapsed, since a
              // formatter may break it over lines. Each tier names its text
              // resolver its own way: the client calls the shared
              // `BindingResolver.resolveTextSource` directly (Phase 2108 retired
              // its private `renderText`), the server through its `renderText`,
              // which is that same function. Phase 2209: the spec is not part of
              // the matched call — `VisPlan.chart` hands the drawing callback the
              // spec with its axis titles filled from the bound fields, so the
              // client passes that spec by name and the server partially applies.
              //
              // Phase 2068: the entry point is `renderSvgWith`, under the scope
              // the tier's own context declares (`provenanceInForce`, which is
              // the installed default when it declares none). The client reaches
              // it as `renderSvgVia` over its lowering memo; `renderSvgWith` IS
              // `renderSvgVia` over the shipped lowering, so the emission path is
              // still one function and only the lowering's cache differs.
              //
              // Phase 2777: each tier names the LAYOUT it draws, so the entry
              // points are the `...At` forms; `renderSvgWith` and `renderSvgVia`
              // are those at the wide layout.
              //
              // Phase 3059: each tier reads the chart once and draws each layout
              // from that reading (`renderStagedSvgAt`), the client's reading
              // through its memo; the emission path is still one function.
              let scope = "(Fuaran.UI.Charts.provenanceInForce ctx.ChartProvenance) ctx.Sources "

              for tier, entry, textOf in
                  [ "client",
                    "Fuaran.UI.Charts.renderStagedViewAt view layout ",
                    "(BindingResolver.resolveTextSource ctx.Sources)"
                    "server", "Fuaran.UI.Charts.renderStagedViewAt inState layout ", "(renderText ctx)" ] do
                  let source = Regex.Replace(rendererSource tier, @"\s+", " ")

                  Expect.equal
                      (occurrences (entry + scope + textOf) source)
                      1
                      (tier
                       + " renders a chart through the shared entry point under its context's scope, exactly once")

                  Expect.equal
                      (occurrences "Fuaran.UI.Charts.renderSvg ctx.Sources" source)
                      0
                      (tier + " no longer reads the process default past its own context")

                  Expect.equal
                      (occurrences "Fuaran.UI.Charts.lower spec" source)
                      0
                      (tier + " no longer lowers-then-emits on its own, which would bypass the option")
          }

          test "the installed scope is what the renderer entry point reads" {
              try
                  clearChartProvenance ()

                  Expect.equal (currentChartProvenance ()) ChartProvenance.Off "it ships Off"

                  Expect.equal
                      (renderSvg BindingResolver.empty textOf baseSpec rows)
                      (emit ChartProvenance.Off baseSpec rows)
                      "Off by default"

                  installChartProvenance ChartProvenance.SpecAndData

                  Expect.equal
                      (renderSvg BindingResolver.empty textOf baseSpec rows)
                      (emit ChartProvenance.SpecAndData baseSpec rows)
                      "an installed scope is honoured"
              finally
                  // Process-global, like the Custom hash floor — a test that
                  // leaves it installed changes what every later test renders.
                  clearChartProvenance ()
          } ]

// ─── Withheld rows and the embedded document (D38) ───────────────────────────
//
// `ChartSpec.WithheldField` marks a row whose values a disclosure gate
// suppressed, and the drawing never states them. The embedded document is a
// second way the same numbers can leave in the same file, so it is searched
// here for a number that appears nowhere but in a withheld row.

/// The withheld row's value: digits no coordinate, tick or hash spells by chance.
let private secret = 7391846.25

let private secretDigits = "7391846"

/// A released row's value, found by the same search, so a search that finds
/// nothing is known to be able to find something.
let private releasedDigits = "5120937"

let private gatedRowsWith (withheldValue: float) : Map<string, obj> list =
    [ Map.ofList [ "quarter", box "Q1"; "revenue", box 5120937.5; "suppressed", box false ]
      Map.ofList [ "quarter", box "Q2"; "revenue", box withheldValue; "suppressed", box true ] ]

let private gatedRows = gatedRowsWith secret

/// The rows come from a binding, so the spec itself carries none of them.
let private gatedBound: ChartSpec<obj> =
    { boundSpec with
        Title = None
        WithheldField = Some "suppressed" }

/// The rows are stated inside the spec.
let private gatedInline: ChartSpec<obj> =
    { gatedBound with
        Source = Binding.Static(Some(gatedRows :> Map<string, obj> seq)) }

/// One chart of each kind: its last row is withheld and holds the secret in every
/// column that says a value, one of them a column no chart here plots. Beside each
/// stand the columns that say where the row was drawn.
let private kinds: (string * ChartSpec<obj> * Map<string, obj> list * string list) list =
    let chart kind x ys =
        { gatedBound with
            Kind = kind
            XField = x
            YFields = ys }

    let row suppressed (places: (string * obj) list) (values: string list) (value: string -> float) =
        Map.ofList (
            ("suppressed", box suppressed)
            :: ("unplotted", box (value "unplotted"))
            :: places
            @ [ for v in values -> v, box (value v) ]
        )

    let two placeA placeB values (amount: string -> float) =
        [ row false placeA values amount; row true placeB values (fun _ -> secret) ]

    let one _ = 5120937.5
    let named n = [ "name", box n ]

    let simple kind =
        string kind, chart kind "name" [ "v" ], two (named "a") (named "b") [ "v" ] one, [ "name" ]

    [ simple ChartKind.Line
      simple ChartKind.Area
      simple ChartKind.Pie
      simple ChartKind.Donut
      simple ChartKind.Treemap
      "Bar with every channel it reads",
      { chart ChartKind.Bar "name" [ "v" ] with
          Interval = Some { Low = "low"; High = "high" }
          FactField = Some "fact"
          SortBy =
              Some
                  { Field = "rank"
                    Direction = SortDirection.Asc } },
      two (named "a") (named "b") [ "v"; "low"; "high"; "rank"; "fact" ] one,
      [ "name" ]
      "Bar in panels",
      { chart ChartKind.Bar "name" [ "v" ] with
          FacetField = Some "panel" },
      two (("panel", box "p") :: named "a") (("panel", box "q") :: named "b") [ "v" ] one,
      [ "name"; "panel" ]
      "Scatter with a path and a size",
      { chart ChartKind.Scatter "x" [ "v" ] with
          PathField = Some "step"
          SizeField = Some "size" },
      two [ "x", box 1.0; "step", box 1.0 ] [ "x", box 2.0; "step", box 2.0 ] [ "v"; "size" ] one,
      [ "step"; "x" ]
      "Histogram",
      { chart ChartKind.Histogram "from" [ "v" ] with
          BinEndField = Some "till" },
      two [ "from", box 0.0; "till", box 1.0 ] [ "from", box 1.0; "till", box 2.0 ] [ "v" ] one,
      [ "from"; "till" ]
      "Heatmap",
      chart ChartKind.Heatmap "name" [ "line"; "v" ],
      two (("line", box "l") :: named "a") (("line", box "l") :: named "b") [ "v" ] one,
      [ "line"; "name" ]
      "BoxPlot",
      { chart ChartKind.BoxPlot "name" [ "q0"; "q1"; "q2"; "q3"; "q4" ] with
          OutlierField = Some "out" },
      two (named "a") (named "b") [ "q0"; "q1"; "q2"; "q3"; "q4"; "out" ] (fun v ->
          match v with
          | "out" -> 9.0
          | "unplotted" -> 0.0
          | q -> float q.[1] - float '0'),
      [ "name" ]
      "RangeBar",
      chart ChartKind.RangeBar "name" [ "from"; "till" ],
      two (named "a") (named "b") [ "from"; "till" ] (fun v -> if v = "from" then 1.0 else 2.0),
      [ "name" ]
      "Treemap in groups",
      { chart ChartKind.Treemap "name" [ "v" ] with
          GroupField = Some "group" },
      two (("group", box "g") :: named "a") (("group", box "g") :: named "b") [ "v" ] one,
      [ "group"; "name" ]
      "Sankey",
      chart ChartKind.Sankey "name" [ "target"; "v" ],
      two (("target", box "t") :: named "a") (("target", box "t") :: named "b") [ "v" ] one,
      [ "name"; "target" ]
      "Choropleth",
      { chart ChartKind.Choropleth "name" [ "v" ] with
          Regions =
              [ for k, at in [ "a", 0.0; "b", 2.0 ] ->
                    { Key = k
                      Label = None
                      LabelAt = None
                      Outline = [ [ at; 0.0; at + 1.0; 0.0; at + 1.0; 1.0 ] ] } ] },
      two (named "a") (named "b") [ "v" ] one,
      [ "name" ] ]

let private recoveredText (svg: string) : string =
    match tryRecover svg with
    | Error e -> failtestf "recovery failed: %s" e
    | Ok recovered -> recovered.SpecJson + "\n" + Option.defaultValue "" recovered.DataJson

[<Tests>]
let withheldTests =
    testList
        "Chart provenance and withheld rows (D38)"
        [ test "the drawing itself never states a withheld value" {
              let svg = emit ChartProvenance.Off gatedBound gatedRows
              Expect.isFalse (svg.Contains secretDigits) "no withheld number without the document"
              Expect.stringContains svg "withheld" "and the row is drawn as withheld"
          }

          test "SpecAndData does not embed a withheld value" {
              let svg = emit ChartProvenance.SpecAndData gatedBound gatedRows
              Expect.stringContains svg releasedDigits "the search can find a released value"
              Expect.isFalse (svg.Contains secretDigits) "the SVG text holds no withheld value"
          }

          test "tryRecover does not return a withheld value" {
              let text = recoveredText (emit ChartProvenance.SpecAndData gatedBound gatedRows)
              Expect.stringContains text releasedDigits "the search can find a released value"
              Expect.isFalse (text.Contains secretDigits) "the recovered feed holds no withheld value"
          }

          test "the staged path both renderers use does not embed a withheld value" {
              let svg =
                  renderStagedSvgAt
                      ChartLayout.Wide
                      ChartProvenance.SpecAndData
                      BindingResolver.empty
                      textOf
                      (stage gatedBound gatedRows)

              Expect.isFalse (svg.Contains secretDigits) "the SVG text holds no withheld value"
          }

          test "SpecOnly does not embed a withheld value stated inside the spec" {
              let svg = emit ChartProvenance.SpecOnly gatedInline gatedRows
              Expect.isFalse (svg.Contains secretDigits) "the spec's own rows hold no withheld value"
          }

          test "the data fingerprint does not depend on a withheld value" {
              // SpecOnly over a bound source prints no row, but a digest that moves
              // with the withheld value lets a reader test a guess at it.
              let fingerprint value =
                  match tryRecover (emit ChartProvenance.SpecOnly gatedBound (gatedRowsWith value)) with
                  | Error e -> failtestf "recovery failed: %s" e
                  | Ok recovered -> recovered.Stamp.DataFingerprint

              Expect.equal (fingerprint secret) (fingerprint 1.0) "two withheld values, one fingerprint"
          }

          test "a withheld row's unplotted column is not embedded" {
              let withExtra =
                  match gatedRowsWith 1.0 with
                  | [ released; withheld ] -> [ released; Map.add "revenueLocal" (box secret) withheld ]
                  | other -> other

              let svg = emit ChartProvenance.SpecAndData gatedBound withExtra
              Expect.isFalse (svg.Contains secretDigits) "a withheld row's other columns stay out of the file"
          }

          test "a released row's unplotted column is embedded" {
              // What the document does today, stated so that a change to it is seen.
              let withExtra =
                  match gatedRowsWith 1.0 with
                  | [ released; withheld ] -> [ Map.add "revenueLocal" (box secret) released; withheld ]
                  | other -> other

              let svg = emit ChartProvenance.SpecAndData gatedBound withExtra
              Expect.stringContains svg secretDigits "the whole feed is carried, plotted or not"
          }

          test "every kind's document leaves the withheld row's values out and draws the same" {
              // The drawing never reads a withheld value, so taking it out of the
              // rows costs a recovered file nothing it could have drawn.
              for name, spec, rows, positions in kinds do
                  let released, withheld = List.head rows, List.last rows
                  let kept = "suppressed" :: positions |> List.sort
                  let redacted = withheldValuesRemoved spec rows

                  Expect.equal (List.head redacted) released (name + ": a released row is carried whole")

                  Expect.equal
                      (List.last redacted |> Map.toList |> List.map fst)
                      kept
                      (name + ": a withheld row keeps where it was drawn and its flag")

                  Expect.isTrue (Map.count withheld > List.length kept) (name + ": the redaction removed something")

                  Expect.equal
                      (emit ChartProvenance.Off spec redacted)
                      (emit ChartProvenance.Off spec rows)
                      (name + ": the same drawing")

                  let svg = emit ChartProvenance.SpecAndData spec rows
                  Expect.stringContains svg "<metadata" (name + ": the chart is drawn, with its document")
                  Expect.isFalse (svg.Contains secretDigits) (name + ": no withheld value")
          }

          test "a channel the kind does not read is a value like any other" {
              let spec =
                  { gatedBound with
                      PathField = Some "revenue"
                      BinEndField = Some "revenue" }

              Expect.equal
                  (withheldValuesRemoved spec gatedRows |> List.last |> Map.containsKey "revenue")
                  false
                  "a bar chart reads neither, so naming the value there does not release it"

              let file =
                  GridExport.chartRecords spec (tableModel spec gatedRows) (sortedRows spec gatedRows)
                  |> sprintf "%A"

              Expect.stringContains file releasedDigits "the downloaded file holds the released value"
              Expect.isFalse (file.Contains secretDigits) "and not the withheld one"
          }

          test "rows a binding carries as its default are redacted too" {
              let stated = Some(gatedRows :> Map<string, obj> seq)

              for name, source in
                  [ "State", Binding.State("feed", stated)
                    "Filter", Binding.Filter("feed", stated)
                    "Selection", Binding.Selection("grid", (fun _ -> Seq.empty), stated, None) ] do
                  let spec = { gatedBound with Source = source }
                  let svg = emit ChartProvenance.SpecOnly spec gatedRows
                  Expect.stringContains svg releasedDigits (name + ": the released rows are carried")
                  Expect.isFalse (svg.Contains secretDigits) (name + ": the withheld value is not")
          }

          test "a pipeline over a table the document states has no document, and the chart is still drawn" {
              let table: Fuaran.Core.Table =
                  { Schema = [ Fuaran.Core.Field.create "revenue" Fuaran.Core.ColumnType.FloatType ]
                    Columns =
                      [ Fuaran.Core.Column.ofCells
                            "revenue"
                            Fuaran.Core.ColumnType.FloatType
                            [ Fuaran.Core.Cell.Float secret ]
                        |> Result.defaultWith (fun e -> failwithf "the column must build: %A" e) ] }

              let embedded = Fuaran.Core.DataSource.Embedded table
              let named = Fuaran.Core.DataSource.Ref "sales"

              let over source pipeline =
                  { gatedBound with
                      Source = Binding.Transform(TransformSource.Data source, pipeline, None) }

              let union source =
                  [ Fuaran.Compute.Transform.Union source ]

              for scope in [ ChartProvenance.SpecOnly; ChartProvenance.SpecAndData ] do
                  for name, spec in
                      [ "its own table", over embedded []
                        "a table a step reads", over named (union embedded) ] do
                      let svg = emit scope spec gatedRows
                      Expect.equal svg (emit ChartProvenance.Off spec gatedRows) (name + ": the drawing alone")

                  // NON-VACUITY: the pipeline is not what refuses it.
                  Expect.stringContains (emit scope (over named (union named)) gatedRows) "<metadata" "a named table"

                  Expect.stringContains
                      (emit
                          scope
                          { over embedded [] with
                              WithheldField = None }
                          gatedRows)
                      "<metadata"
                      "a chart that withholds nothing is carried as it was"
          }

          test "a chart that declares no withheld column carries its rows as they are" {
              let spec =
                  { gatedInline with
                      WithheldField = None }

              match tryRecover (emit ChartProvenance.SpecAndData spec gatedRows) with
              | Error e -> failtestf "recovery failed: %s" e
              | Ok recovered ->
                  Expect.equal recovered.SpecJson (specWireJson spec) "the spec byte for byte"
                  Expect.equal recovered.DataJson (Some(dataWireJson gatedRows)) "the feed byte for byte"
          }

          test "a document's stamp is the one its source re-derives, and the one its own content does" {
              match tryRecover (emit ChartProvenance.SpecAndData gatedInline gatedRows) with
              | Error e -> failtestf "recovery failed: %s" e
              | Ok recovered ->
                  Expect.equal recovered.Stamp (stampOf gatedInline (Some gatedRows)) "from the chart and its rows"

                  Expect.equal
                      recovered.Stamp.SpecHash
                      ("sha256:" + Fuaran.Core.Hash.sha256Hex recovered.SpecJson)
                      "from the spec the file carries"

                  Expect.equal
                      recovered.Stamp.DataFingerprint
                      (dataFingerprintOf (Some(withheldValuesRemoved gatedInline gatedRows)))
                      "from the rows the file carries"
          }

          test "withheldValuesRemoved clears a chart whose series are read off its rows" {
              let derived = { gatedBound with YFields = [] }

              let left =
                  withheldValuesRemoved derived gatedRows
                  |> List.exists (Map.containsKey "revenue" >> not)

              Expect.isTrue left "the withheld row loses the series value the chart derives"
          } ]
