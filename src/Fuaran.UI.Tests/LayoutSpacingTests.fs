module Fuaran.UI.Tests.LayoutSpacingTests

// ============================================================================
//  Phase 2794 — a gap-spaced layout container owns the spacing between its
//  children (docs/DECISIONS.md D35).
//
//  Every node wrapper carries `.fuaran-node { margin-bottom }`, which is the
//  spacing of a node in plain flow. Inside a stack, a grid or a dashboard that
//  margin was ADDED to the container's `gap`: a stack declared at 12px read
//  20px, a grid's rows sat further apart than its columns, and a child box
//  carried one margin per level of nesting, which lifted its controls above a
//  lone control beside it in a bottom-aligned row.
//
//  The claims, each a source read of the PACKAGED stylesheet (the artefact a
//  host serves, copied into the test bin by the fsproj):
//
//   1. Each gap-spaced container zeroes the node margin on its DIRECT children,
//      with a selector that outranks `.fuaran-node` whatever the order.
//   2. Nothing else in the sheet gives those children a margin back, so the
//      effective spacing between them is the container's gap token alone.
//   3. A node in plain flow keeps its margin (the base rule is unchanged).
//   4. Masonry keeps its own container-owned row spacing: multi-column layout
//      has no row gap, so `.fuaran-layout-masonry > *` is the rule that spaces
//      its rows, and it is a container rule rather than a node margin.
// ============================================================================

open System
open System.IO
open System.Text.RegularExpressions
open Expecto

let private css: string =
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fuaran-reference.css"))

/// Comments stripped: the prose above a rule names the selectors it discusses.
let private cssNoComments: string = Regex.Replace(css, @"/\*[\s\S]*?\*/", "")

/// Every innermost rule as (selectors, declarations). A rule nested in an
/// at-rule is still innermost, so it is read too.
let private rules: (string list * string) list =
    Regex.Matches(cssNoComments, @"([^{}]+)\{([^{}]*)\}")
    |> Seq.map (fun m ->
        let selectors =
            m.Groups[1].Value.Split(',')
            |> Array.map (fun s -> Regex.Replace(s.Trim(), @"\s+", " "))
            |> Array.toList

        selectors, m.Groups[2].Value)
    |> Seq.toList

/// The value of `property` in a declaration block, if declared.
let private declared (property: string) (body: string) : string option =
    let m =
        Regex.Match(body, @"(?:^|[;\s])" + Regex.Escape property + @"\s*:\s*([^;]+)")

    if m.Success then Some(m.Groups[1].Value.Trim()) else None

let private rulesFor (selector: string) : string list =
    rules
    |> List.filter (fun (selectors, _) -> List.contains selector selectors)
    |> List.map snd

/// The gap-spaced layout containers whose direct children are node wrappers,
/// with the gap token each declares. D35 names these three and no others.
let private containers: (string * string) list =
    [ ".fuaran-layout-stack", "var(--fuaran-space-md, 12px)"
      ".fuaran-layout-grid", "var(--fuaran-space-md, 12px)"
      ".fuaran-layout-dashboard", "var(--fuaran-space-lg, 16px)" ]

[<Tests>]
let tests =
    testList
        "Phase 2794 - layout containers own the spacing between their children"
        [ for container, gapToken in containers do
              test $"{container}: its direct child nodes keep no margin" {
                  let child = container + " > .fuaran-node"

                  let zeroed =
                      rulesFor child
                      |> List.exists (fun body ->
                          declared "margin-bottom" body = Some "0" || declared "margin" body = Some "0")

                  Expect.isTrue
                      zeroed
                      $"no rule zeroes the node margin on `{child}`: the `.fuaran-node` margin is added to the container's gap, so the spacing a reader sees is not the gap the container declares (D35)"
              }

              test $"{container}: the spacing between its children is its gap token alone" {
                  let gaps = rulesFor container |> List.choose (declared "gap")

                  Expect.equal
                      gaps
                      [ gapToken ]
                      $"`{container}` declares a gap other than {gapToken}; D35 keeps the tokens and tightens to them"

                  // Any rule reaching the direct children: `> .fuaran-node` or
                  // `> *`. None may set a non-zero margin, or the effective
                  // spacing is the gap plus that margin again.
                  let reaching =
                      rules
                      |> List.filter (fun (selectors, _) ->
                          selectors
                          |> List.exists (fun s -> s = container + " > .fuaran-node" || s = container + " > *"))
                      |> List.map snd

                  for body in reaching do
                      for property in [ "margin"; "margin-bottom"; "margin-top"; "margin-block"; "margin-block-end" ] do
                          match declared property body with
                          | Some v when v <> "0" ->
                              failtestf
                                  "a rule gives the children of `%s` `%s: %s`, so the space between them is the gap plus that margin"
                                  container
                                  property
                                  v
                          | _ -> ()
              }

          test "a node in plain flow keeps its margin" {
              Expect.equal
                  (rulesFor ".fuaran-node" |> List.choose (declared "margin-bottom"))
                  [ "var(--fuaran-space-sm, 8px)" ]
                  "the base `.fuaran-node` margin moved; D35 keeps it as the spacing of a node no layout container spaces (a card body, a pane, a disclosure)"
          }

          test "masonry's rows are spaced by its own container rule" {
              Expect.equal
                  (rulesFor ".fuaran-layout-masonry > *" |> List.choose (declared "margin-bottom"))
                  [ "var(--fuaran-space-md, 12px)" ]
                  "multi-column layout has no row gap, so `.fuaran-layout-masonry > *` is what spaces a masonry's rows; D35 leaves it as the container's own rule"
          } ]

// ============================================================================
//  Phase 3206 — a narrow screen keeps the layout the author declared.
//
//  The narrow-screen rules sit in two `@media (max-width: …)` blocks. Each
//  claim below is a source read of those blocks in the packaged sheet; the
//  layout they produce at 390, 700 and 1280px is measured in a real browser by
//  `tests/content-js/narrow-layout.mjs`.
//
//   1. A row that does not wrap becomes a column below 640px; a wrapping row
//      (`.fuaran-stack-wrap`) stays a row.
//   2. Below 768px a grid from a count becomes two columns, except a grid of
//      one (`.fuaran-layout-grid-single`) and a declared template
//      (`.fuaran-layout-grid-declared`); a masonry likewise, except a masonry
//      of one (`.fuaran-layout-masonry-single`).
//   3. Below 640px a grid from a count becomes one column; a declared template
//      is never rewritten, and scrolls inside itself rather than pushing the
//      page sideways.
// ============================================================================

/// The innermost rules of the `@media (max-width: <px>)` blocks, as
/// (selectors, declarations). Selectors are split on commas outside brackets.
let private narrowRules (px: int) : (string list * string) list =
    let header = $"@media (max-width: {px}px)"

    let blocks =
        let mutable from = 0
        let found = ResizeArray<string>()

        while cssNoComments.IndexOf(header, from, StringComparison.Ordinal) >= 0 do
            let at = cssNoComments.IndexOf(header, from, StringComparison.Ordinal)
            let openAt = cssNoComments.IndexOf('{', at)
            let mutable depth = 1
            let mutable i = openAt + 1

            while depth > 0 do
                match cssNoComments[i] with
                | '{' -> depth <- depth + 1
                | '}' -> depth <- depth - 1
                | _ -> ()

                i <- i + 1

            found.Add(cssNoComments.Substring(openAt + 1, i - openAt - 2))
            from <- i

        List.ofSeq found

    let splitSelectors (s: string) =
        let parts = ResizeArray<string>()
        let current = Text.StringBuilder()
        let mutable depth = 0

        for c in s do
            match c with
            | '(' ->
                depth <- depth + 1
                current.Append c |> ignore
            | ')' ->
                depth <- depth - 1
                current.Append c |> ignore
            | ',' when depth = 0 ->
                parts.Add(current.ToString())
                current.Clear() |> ignore
            | _ -> current.Append c |> ignore

        parts.Add(current.ToString())
        parts |> Seq.map (fun p -> Regex.Replace(p.Trim(), @"\s+", " ")) |> List.ofSeq

    [ for block in blocks do
          for m in Regex.Matches(block, @"([^{}]+)\{([^{}]*)\}") do
              splitSelectors m.Groups[1].Value, m.Groups[2].Value ]

/// The selectors in the `px` block that set `property` to a value matching `value`.
let private narrowSelectorsSetting (px: int) (property: string) (value: string) : string list =
    narrowRules px
    |> List.filter (fun (_, body) ->
        match declared property body with
        | Some v -> Regex.IsMatch(v, value)
        | None -> false)
    |> List.collect fst

[<Tests>]
let narrowScreenTests =
    testList
        "Phase 3206 - a narrow screen keeps the layout the author declared"
        [ test "below 640px a row that does not wrap becomes a column, and a wrapping row stays a row" {
              let columnised = narrowSelectorsSetting 640 "flex-direction" "^column"

              Expect.contains
                  columnised
                  ".fuaran-stack-horizontal:where(:not(.fuaran-stack-wrap))"
                  "a row that does not wrap must still collapse to a column on a phone"

              for s in columnised do
                  Expect.isFalse
                      (s = ".fuaran-stack-horizontal"
                       || s.Contains(".fuaran-stack-wrap") && not (s.Contains(":not(.fuaran-stack-wrap)")))
                      $"`{s}` turns a WRAPPING row into a column: one item to a line, where the row would have taken the lines it needs"

              for px in [ 768; 640 ] do
                  for s in narrowSelectorsSetting px "flex-wrap" "^nowrap" do
                      Expect.isFalse (s.Contains("stack")) $"`{s}` stops a row from wrapping below {px}px"
          }

          test "below 768px a counted grid becomes two columns, except a grid of one and a declared template" {
              let halved = narrowSelectorsSetting 768 "grid-template-columns" @"^repeat\(2, 1fr\)"

              Expect.equal
                  halved
                  [ ".fuaran-layout-grid:where(:not(.fuaran-layout-grid-declared):not(.fuaran-layout-grid-single))" ]
                  "the md rule must exclude a declared template (the author's answer) and a grid of one (never widened)"
          }

          test "below 768px a masonry becomes two columns, except a masonry of one" {
              Expect.equal
                  (narrowSelectorsSetting 768 "column-count" @"^2")
                  [ ".fuaran-layout-masonry:where(:not(.fuaran-layout-masonry-single))" ]
                  "the md rule must not widen a masonry of one"
          }

          test "below 640px a counted grid becomes one column, and a declared template is never rewritten" {
              Expect.equal
                  (narrowSelectorsSetting 640 "grid-template-columns" @".")
                  [ ".fuaran-layout-grid:where(:not(.fuaran-layout-grid-declared))" ]
                  "the sm rule rewrites every grid from a count and leaves a declared template as written"

              for px in [ 768; 640 ] do
                  for selectors, body in narrowRules px do
                      if declared "grid-template-columns" body |> Option.isSome then
                          for s in selectors do
                              Expect.isTrue
                                  (s.Contains(":not(.fuaran-layout-grid-declared)"))
                                  $"`{s}` below {px}px rewrites a declared template"
          }

          test "a declared template scrolls inside itself on a narrow screen rather than pushing the page sideways" {
              Expect.contains
                  (narrowSelectorsSetting 768 "overflow-x" "^auto")
                  ".fuaran-layout-grid.fuaran-layout-grid-declared"
                  "fixed tracks wider than a phone would overflow the page"
          }

          test "a wide screen is untouched: none of the narrow-screen facts is read outside the narrow blocks" {
              let outside =
                  rules
                  |> List.filter (fun (selectors, _) ->
                      selectors
                      |> List.exists (fun s ->
                          s.Contains("fuaran-layout-grid-declared")
                          || s.Contains("fuaran-layout-grid-single")
                          || s.Contains("fuaran-layout-masonry-single")))
                  |> List.length

              let inside =
                  [ 768; 640 ]
                  |> List.sumBy (fun px ->
                      narrowRules px
                      |> List.filter (fun (selectors, _) ->
                          selectors
                          |> List.exists (fun s ->
                              s.Contains("fuaran-layout-grid-declared")
                              || s.Contains("fuaran-layout-grid-single")
                              || s.Contains("fuaran-layout-masonry-single")))
                      |> List.length)

              Expect.equal
                  outside
                  inside
                  "a rule reading a narrow-screen fact outside the narrow blocks changes the wide layout"
          } ]
