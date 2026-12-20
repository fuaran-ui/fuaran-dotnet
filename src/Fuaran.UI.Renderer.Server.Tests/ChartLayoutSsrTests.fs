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

/// The cases with a lowered drawing (a refused chart draws none).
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

          test "the doubled markup costs at most twice the single wide chart (measured 1.63x to 1.87x)" {
              for name, node in drawnCases do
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
