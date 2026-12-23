module Fuaran.UI.Renderer.Server.Tests.ChartLayoutSsrTests

// ============================================================================
//  Phase 2777 (D87) — a chart stays legible in a narrow column, server-rendered.
//
//  A server cannot measure the column a page is read in, so by default it
//  draws a lowered chart in BOTH layouts, wide first, inside one container the
//  reference stylesheet queries; a host that knows the width names one layout
//  and gets exactly that drawing. These tests pin the markup, the accessible
//  name both drawings share, the legibility of the compact drawing with no
//  script running, and what the doubled markup costs.
// ============================================================================

open System
open System.Text.RegularExpressions
open Expecto
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.Renderer
open Fuaran.UI.Renderer.Server

let private wide = Charts.ChartLayout.Wide
let private compact = Charts.ChartLayout.Compact

let private renderBoth (node: Node<obj>) : string =
    Render.render BindingResolver.empty node

let private renderAt (layout: Charts.ChartLayout) (node: Node<obj>) : string =
    Render.renderWithChartLayout layout Registry.empty BindingResolver.empty node

/// Every `<svg class="fuaran-drawing" …>…</svg>` in a render, in order. A
/// lowered drawing holds no nested `<svg>`, so the first close ends it.
let private drawings (html: string) : string list =
    Regex.Matches(html, "<svg class=\"fuaran-drawing\"[\\s\\S]*?</svg>")
    |> Seq.cast<Match>
    |> Seq.map (fun m -> m.Value)
    |> List.ofSeq

let private occurrences (needle: string) (html: string) : int =
    Regex.Matches(html, Regex.Escape needle).Count

let private viewBoxWidth (svg: string) : float =
    let m = Regex.Match(svg, "viewBox=\"[-0-9.]+ [-0-9.]+ ([0-9.]+) [0-9.]+\"")

    if m.Success then
        float m.Groups[1].Value
    else
        failtestf "no viewBox in %s" svg

let private fontSizes (svg: string) : float list =
    Regex.Matches(svg, "font-size=\"([0-9.]+)px\"")
    |> Seq.cast<Match>
    |> Seq.map (fun m -> float m.Groups[1].Value)
    |> List.ofSeq

let private viewBoxHeight (svg: string) : float =
    let m = Regex.Match(svg, "viewBox=\"[-0-9.]+ [-0-9.]+ [0-9.]+ ([0-9.]+)\"")

    if m.Success then
        float m.Groups[1].Value
    else
        failtestf "no viewBox in %s" svg

/// Every drawn label's extent in viewBox units: its measured width placed by its
/// anchor, from 0.8 of its size above the baseline to 0.2 below. A rotated label
/// is End-anchored and turned counter-clockwise, so it runs left and down.
let private labelExtents (svg: string) : (string * float * float * float * float) list =
    let attr (attrs: string) (name: string) =
        let m = Regex.Match(attrs, " " + name + "=\"([^\"]*)\"")
        if m.Success then Some m.Groups[1].Value else None

    Regex.Matches(svg, "<text class=\"fuaran-drawing-label\"([^>]*)>([^<]*)</text>")
    |> Seq.cast<Match>
    |> Seq.map (fun m ->
        let attrs = m.Groups[1].Value
        let text = Net.WebUtility.HtmlDecode m.Groups[2].Value
        let x = float (attr attrs "x" |> Option.get)
        let y = float (attr attrs "y" |> Option.get)

        let size =
            attr attrs "font-size"
            |> Option.map (fun s -> float (s.TrimEnd('p', 'x')))
            |> Option.defaultValue 0.0

        let w = TextMetrics.width size text

        let rotation =
            attr attrs "transform"
            |> Option.map (fun t -> float (Regex.Match(t, "rotate\\((-?[0-9.]+)").Groups[1].Value))
            |> Option.filter (fun d -> d <> 0.0)

        match rotation with
        | Some deg ->
            let rad = abs deg * Math.PI / 180.0
            text, x - w * cos rad, y - 0.8 * size, x, y + w * sin rad + 0.2 * size
        | None ->
            let x0 =
                match attr attrs "text-anchor" with
                | Some "middle" -> x - w / 2.0
                | Some "end" -> x - w
                | _ -> x

            text, x0, y - 0.8 * size, x0 + w, y + 0.2 * size)
    |> List.ofSeq

/// The cases with a lowered drawing. A refused chart has one since Phase 3127: its words.
let private drawnCases =
    ChartTableCases.cases
    |> List.filter (fun (_, node) -> not (List.isEmpty (drawings (renderAt wide node))))

/// A scatter whose wide drawing is past the responsive ceiling.
let private largeScatter: Node<obj> =
    Fuaran.chart
        "chart-large"
        { Defaults.chart<obj> with
            Kind = ChartKind.Scatter
            XField = "x"
            YFields = [ "y" ]
            Title = Some(TextSource.Literal "Many points")
            Source =
                Binding.Static(
                    Some(
                        Seq.ofList
                            [ for i in 1..1500 -> Map.ofList [ "x", box (float i); "y", box (float ((i * 37) % 101)) ] ]
                    )
                ) }

[<Tests>]
let chartLayoutSsrTests =
    testList
        "Phase 2777 — a chart's two layouts, server-rendered"
        [ test "by default a chart draws both layouts, wide first, in the queried container" {
              Expect.isNonEmpty drawnCases "the suite has drawn charts"

              for name, node in drawnCases do
                  let html = renderBoth node
                  Expect.equal (occurrences "<div class=\"fuaran-chart-layouts\"" html) 1 (name + ": one container")

                  let wideAt =
                      html.IndexOf("<div class=\"fuaran-chart-layout-wide\">", StringComparison.Ordinal)

                  let compactAt =
                      html.IndexOf("<div class=\"fuaran-chart-layout-compact\">", StringComparison.Ordinal)

                  Expect.isGreaterThan wideAt 0 (name + ": the wide drawing")
                  Expect.isGreaterThan compactAt wideAt (name + ": the compact drawing, after the wide fallback")
                  Expect.equal (drawings html).Length 2 (name + ": two drawings")
                  Expect.isFalse (html.Contains "<script") (name + ": no script")
          }

          test "the wide drawing in the pair is the single wide drawing, byte for byte; likewise compact" {
              for name, node in drawnCases do
                  let both = drawings (renderBoth node)
                  Expect.equal both[0] (drawings (renderAt wide node) |> List.exactlyOne) (name + ": wide")
                  Expect.equal both[1] (drawings (renderAt compact node) |> List.exactlyOne) (name + ": compact")
          }

          test "a host that names a layout gets exactly that drawing, with no container" {
              for name, node in drawnCases do
                  for layout in [ wide; compact ] do
                      let html = renderAt layout node
                      Expect.equal (drawings html).Length 1 (name + ": one drawing")
                      Expect.isFalse (html.Contains "fuaran-chart-layout") (name + ": no layout container")

                  Expect.equal
                      (viewBoxWidth (drawings (renderAt compact node)).Head)
                      320.0
                      (name + ": the compact canvas")
          }

          test "both drawings name the one data table, whose id occurs once" {
              for name, node in drawnCases do
                  let html = renderBoth node
                  let id = Accessibility.chartTableId ("chart-" + name)

                  if html.Contains "<details class=\"fuaran-chart-table\"" then
                      Expect.equal (occurrences ("id=\"" + id + "\"") html) 1 (name + ": the id occurs once")

                      for svg in drawings html do
                          Expect.stringContains svg ("aria-details=\"" + id + "\"") (name + ": the drawing names it")
          }

          test "at a 320-pixel column, the script-free compact drawing renders no text below 12 pixels" {
              let mutable measured = 0

              for name, node in drawnCases do
                  let svg = (drawings (renderBoth node))[1]
                  let scale = 320.0 / viewBoxWidth svg

                  for size in fontSizes svg do
                      measured <- measured + 1
                      Expect.isGreaterThanOrEqual (size * scale) 12.0 (sprintf "%s: text at %gpx" name (size * scale))

              Expect.isGreaterThan measured 0 "the compact drawings carry sized text to measure"
          }

          // A browser clips an svg at its viewBox, so text that leaves it is drawn cut off.
          test "no compact drawing's text lies outside its viewBox" {
              let mutable measured = 0

              for name, node in drawnCases do
                  let svg = (drawings (renderBoth node))[1]
                  let w, h = viewBoxWidth svg, viewBoxHeight svg

                  for text, x0, y0, x1, y1 in labelExtents svg do
                      if text <> "" then
                          measured <- measured + 1

                          Expect.isTrue
                              (x0 >= -0.5 && y0 >= -0.5 && x1 <= w + 0.5 && y1 <= h + 0.5)
                              (sprintf
                                  "%s: %A spans x %.1f..%.1f, y %.1f..%.1f, outside the %gx%g viewBox"
                                  name
                                  text
                                  x0
                                  x1
                                  y0
                                  y1
                                  w
                                  h)

              Expect.isGreaterThan measured 0 "the compact drawings carry text to measure"
          }

          test "the doubled markup costs at most twice the single wide chart (measured 1.63x to 1.87x)" {
              // A refused chart is a line of words, shorter than the container round them.
              for name, node in drawnCases |> List.filter (fun (name, _) -> name <> "bar-refused-series") do
                  let single = (renderAt wide node).Length
                  let both = (renderBoth node).Length
                  let ratio = float both / float single

                  Expect.isLessThanOrEqual
                      ratio
                      2.0
                      (sprintf "%s: %d characters against %d alone (%.2fx)" name both single ratio)
          }

          test "past the responsive ceiling the wide drawing is emitted alone" {
              let wideSvg = drawings (renderAt wide largeScatter) |> List.exactlyOne

              Expect.isGreaterThan
                  wideSvg.Length
                  ElementPlan.VisPlan.ResponsiveChartCeiling
                  "the case is past the ceiling"

              let html = renderBoth largeScatter
              Expect.equal (drawings html) [ wideSvg ] "one drawing, the wide one"
              Expect.isFalse (html.Contains "fuaran-chart-layout") "no layout container"
          } ]

/// Phase 3129 (D94) — a chart whose values a reader drags is served as a picture: drawn with
/// what state holds under each key, and saying nothing of a slider until a script makes one.
[<Tests>]
let heldValueTests =
    let node =
        Fuaran.chart
            "held"
            { Defaults.chart<obj> with
                Kind = ChartKind.Bar
                XField = "quarter"
                YFields = [ "revenue" ]
                Source =
                    Binding.Static(
                        Some(
                            Seq.ofList
                                [ Map.ofList [ "quarter", box "Q1"; "revenue", box 120.0 ]
                                  Map.ofList [ "quarter", box "Q2"; "revenue", box 150.0 ] ]
                        )
                    )
                Handles =
                    [ Fuaran.movableLine "Target" "secret.target" (0.0, 200.0) 100.0
                      Fuaran.movablePoint "The second" "secret.second" (0.0, 200.0) "revenue" "Q2" ] }

    let drawn (state: (string * obj) list) =
        Render.renderWithChartLayout
            wide
            Registry.empty
            { BindingResolver.empty with
                State = Map.ofList state }
            node

    testList
        "Phase 3129 — a chart whose values are in state"
        [ test "it is drawn with them, and at rest where state holds nothing it can use" {
              let rest = drawn []
              let held = drawn [ "secret.target", box 160.0; "secret.second", box 40.0 ]
              Expect.notEqual (drawings held) (drawings rest) "the picture moves"
              Expect.stringContains held "Peak revenue at Q1, 120." "and what it says is of what it draws"
              Expect.equal (drawn [ "secret.target", box "high" ]) rest "a value of the wrong kind is none"
          }

          test "no slider, no tab stop and no key reaches the page" {
              let html = drawn [ "secret.target", box 160.0 ]

              for word in [ "slider"; "tabindex"; "secret"; "fuaran-drawing-handle" ] do
                  Expect.isFalse (html.Contains word) word
          } ]
