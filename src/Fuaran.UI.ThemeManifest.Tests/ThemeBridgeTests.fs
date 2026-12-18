module Fuaran.UI.ThemeManifest.Tests.ThemeBridgeTests

// ─── ThemeManifest → host-styling bridge emitter (Phase 165) ────
//
// Acceptance criteria covered:
//   - A manifest projected from a brand stylesheet emits a bridge that
//     renders Fuaran chrome in the host's brand with zero hand-authoring,
//     using `var()` references so host tokens stay canonical.
//   - The coverage report names every unmapped contract variable + its
//     reference-default fallback, and every unused host token.
//   - The verification hook fails (with the violating role + values) when
//     a mapped token breaks a declared contrast floor; passes when it
//     holds; reports usage budgets as observer-assisted.
//   - Ingest → emit → re-project round-trips to an equivalent manifest
//     (golden-locked, literal mode).

open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
open Expecto
open Fuaran.UI.Types
open Fuaran.UI.ThemeManifest
open Fuaran.UI.ThemeManifest.ThemeBridge

/// A brownfield manifest in the Example-C shape: raw `--color-*` tokens
/// (no inferable role), with the operator's role bindings added —
/// `Tone.Brand` → the brand accent, `page-surface` / `body-text` named
/// roles → the surface + ink. The shape Phase 149 + an operator produce.
let private brownfield: ThemeManifest =
    let m =
        Project.projectFromCssCustomProperties
            """
            :root {
              --color-brand: #2563eb;
              --color-success: #16a34a;
              --color-text: #0f172a;
              --color-surface: #ffffff;
              --color-unused: #abcdef;
            }
            """

    { m with
        Roles =
            [ { Role = ManifestRole.Tone ToneVariant.Brand
                TokenName = "color-brand" }
              { Role = ManifestRole.Tone ToneVariant.Success
                TokenName = "color-success" }
              { Role = ManifestRole.Named "body-text"
                TokenName = "color-text" }
              { Role = ManifestRole.Named "page-surface"
                TokenName = "color-surface" } ] }

[<Tests>]
let tests =
    testList
        "ThemeBridge"
        [

          // ─── Emission (reference mode — the default) ──────────────

          test "emitCss reference mode binds contract variables to host tokens via var()" {
              let result = ThemeBridge.emitCss brownfield BridgeOptions.tonesOnly

              Expect.stringContains result.Css "--fuaran-tone-brand-fg: var(--color-brand);" "brand accent → fg"
              Expect.stringContains result.Css "--fuaran-tone-success-fg: var(--color-success);" "success accent → fg"
              Expect.stringContains result.Css "--fuaran-tone-default-fg: var(--color-text);" "body-text → default fg"

              Expect.stringContains
                  result.Css
                  "--fuaran-tone-default-bg: var(--color-surface);"
                  "page-surface → default bg"

              Expect.stringContains result.Css ":root {" "default scope"
          }

          test "emitCss literal mode copies the resolved value instead of a var() reference" {
              let result =
                  ThemeBridge.emitCss
                      brownfield
                      { BridgeOptions.tonesOnly with
                          Mode = EmitMode.Literal }

              Expect.stringContains result.Css "--fuaran-tone-brand-fg: #2563eb;" "brand accent copied literally"
              Expect.isFalse (result.Css.Contains "var(--color-brand)") "no var() reference in literal mode"
          }

          test "emitCss honours the scope selector" {
              let result =
                  ThemeBridge.emitCss
                      brownfield
                      { BridgeOptions.tonesOnly with
                          Scope = ".themed-region" }

              Expect.stringContains result.Css ".themed-region {" "container scope emitted"
              Expect.isFalse (result.Css.Contains ":root {") "no :root when scoped to a container"
          }

          // ─── Coverage report ──────────────────────────────────────

          test "coverage report names mapped roles, fallbacks, and unused host tokens" {
              let result = ThemeBridge.emitCss brownfield BridgeOptions.tonesOnly
              let cov = result.Coverage

              // brand-fg, success-fg, default-fg, default-bg mapped.
              Expect.isTrue
                  (cov.Mapped |> List.exists (fun m -> m.FuaranVar = "--fuaran-tone-brand-fg"))
                  "brand fg is a mapped entry"

              Expect.isTrue
                  (cov.Mapped
                   |> List.exists (fun m -> m.FuaranVar = "--fuaran-tone-default-bg" && m.HostToken = "color-surface"))
                  "default bg maps to the surface host token"

              // warning fg was never bound → fell back to its reference default.
              match
                  cov.Fallbacks
                  |> List.tryFind (fun f -> f.FuaranVar = "--fuaran-tone-warning-fg")
              with
              | Some f -> Expect.equal f.ReferenceDefault "#b45309" "warning fg falls back to its reference default"
              | None -> failtest "warning fg must be reported as a fallback"

              // brand bg/border were never bound either.
              Expect.isTrue
                  (cov.Fallbacks |> List.exists (fun f -> f.FuaranVar = "--fuaran-tone-brand-bg"))
                  "brand bg fell back (only the accent fg was bound)"

              // color-unused bound to no contract variable.
              Expect.contains cov.UnusedHostTokens "color-unused" "the unbound host token is reported unused"
              Expect.isFalse (List.contains "color-brand" cov.UnusedHostTokens) "color-brand was used, not unused"
          }

          test "coverage report renders to console + Markdown" {
              let result = ThemeBridge.emitCss brownfield BridgeOptions.tonesOnly
              let console = ThemeBridge.CoverageReport.toConsole result.Coverage
              let md = ThemeBridge.CoverageReport.toMarkdown result.Coverage

              Expect.stringContains console "Theme-bridge coverage:" "console summary present"
              Expect.stringContains console "color-unused" "console lists the unused token"
              Expect.stringContains md "## Theme-bridge coverage" "markdown heading present"
              Expect.stringContains md "| `--fuaran-tone-brand-fg` | `color-brand` |" "markdown maps brand fg"
          }

          test "family selection scopes emission (Tones excluded → no tone vars)" {
              let result =
                  ThemeBridge.emitCss
                      brownfield
                      { BridgeOptions.defaults with
                          Families = Set.singleton ContractFamily.Spacing }

              Expect.isFalse (result.Css.Contains "--fuaran-tone-") "no tone variables when only Spacing is selected"
          }

          // ─── Verification hook (Phase 146 composition) ────────────

          test "verify fails a contrast floor a mapped token breaks, naming the role + values" {
              let manifest =
                  { ThemeManifest.empty with
                      Tokens =
                          [ { Name = "ink"
                              Type = "color"
                              Value = "#cccccc" // far too light for 7:1 on white
                              Description = None
                              Role = None }
                            { Name = "paper"
                              Type = "color"
                              Value = "#ffffff"
                              Description = None
                              Role = None } ]
                      Roles =
                          [ { Role = ManifestRole.Named "body-text"
                              TokenName = "ink" }
                            { Role = ManifestRole.Named "page-surface"
                              TokenName = "paper" } ]
                      Invariants = [ Invariant.create (InvariantKind.ContrastFloor("body-text", 7.0)) ] }

              let result = ThemeBridge.verify manifest
              let violations = ThemeBridge.VerificationResult.violations result

              Expect.equal (List.length violations) 1 "one contrast violation"
              let v = List.head violations
              Expect.equal v.Role "body-text" "the violating role is named"
              Expect.equal v.Foreground (Some "#cccccc") "the resolved foreground is carried"
              Expect.equal v.Background (Some "#ffffff") "the resolved background is carried"

              match v.Ratio with
              | Some r -> Expect.isLessThan r 7.0 "the observed ratio is below the floor"
              | None -> failtest "a violation must carry the observed ratio"

              Expect.isFalse (ThemeBridge.VerificationResult.passed result) "the gate fails"
          }

          test "verify passes a contrast floor that holds (reference-default tone surfaces)" {
              // No tokens → the Default tone resolves to its reference
              // defaults (#1f2937 on #ffffff), which clears 4.5:1.
              let manifest =
                  { ThemeManifest.empty with
                      Invariants = [ Invariant.create (InvariantKind.ContrastFloor("Default", 4.5)) ] }

              let result = ThemeBridge.verify manifest

              Expect.isTrue (ThemeBridge.VerificationResult.passed result) "the floor holds against reference defaults"

              match result.ContrastChecks with
              | [ c ] -> Expect.equal c.Status CheckStatus.Passed "the single check passed"
              | _ -> failtest "exactly one contrast check expected"
          }

          test "verify reports usage-budget + motion invariants as observer-assisted (deferred)" {
              let manifest =
                  { ThemeManifest.empty with
                      Invariants =
                          [ Invariant.create (InvariantKind.UsageBudget("color.brand", 9.0, 3.0))
                            Invariant.create (
                                InvariantKind.MotionVoice
                                    { MaxDurationMs = 240
                                      Easing = Some "ease-out" }
                            ) ] }

              let result = ThemeBridge.verify manifest

              Expect.isEmpty result.ContrastChecks "no contrast checks for a budget/motion-only manifest"
              Expect.equal (List.length result.Deferred) 2 "both non-contrast invariants are deferred"

              Expect.isTrue
                  (result.Deferred |> List.exists (fun d -> d.Description.Contains "UsageBudget"))
                  "the usage budget is deferred"
          }

          // ─── Round-trip golden (ingest → emit → re-project) ───────

          test "round-trip: ingest --fuaran-tone-* → emit (literal) → re-project agrees" {
              let css =
                  """
                  :root {
                    --fuaran-tone-brand-bg: #3b5bdb;
                    --fuaran-tone-brand-fg: #ffffff;
                    --fuaran-tone-brand-border: #2f48af;
                    --fuaran-tone-success-bg: #2f9e44;
                    --fuaran-tone-critical-bg: #e03131;
                  }
                  """

              let m1 = Project.projectFromFuaranToneVars css

              let emitted =
                  ThemeBridge.emitCss
                      m1
                      { BridgeOptions.tonesOnly with
                          Mode = EmitMode.Literal }

              let m2 = Project.projectFromFuaranToneVars emitted.Css

              // Manifests agree: same token name→value map, same role set.
              let tokenMap (m: ThemeManifest) =
                  m.Tokens |> List.map (fun t -> t.Name, t.Value) |> Map.ofList

              Expect.equal (tokenMap m2) (tokenMap m1) "token name→value maps agree after the round-trip"
              Expect.equal (Set.ofList m2.Roles) (Set.ofList m1.Roles) "role bindings agree after the round-trip"
          }

          // ─── One-call composition ─────────────────────────────────

          test "emitAndVerify returns both the bridge and the verification" {
              let bridge, verification =
                  ThemeBridge.emitAndVerify brownfield BridgeOptions.tonesOnly

              Expect.stringContains bridge.Css "--fuaran-tone-brand-fg" "the bridge was emitted"
              Expect.isTrue (ThemeBridge.VerificationResult.passed verification) "no declared floors to break"
          } ]

// ─── Phase 3091 — the emitter refuses unsafe values ─────────────
//
// The three caller-supplied strings the bridge writes into a stylesheet — a
// token's value (literal mode), a token's name (reference mode) and the scope
// selector — each meet a floor. The hostile values are the shared sanitization
// corpus's `theme-css` group, read from the corpus rather than restated, so a
// case the corpus gains is a case this suite runs. No corpus group is added:
// one host has this emitter.

/// One `theme-css` case: its id, its input and, for a hostile case, the
/// patterns that must not match the emitted rule.
type private ThemeCssCase =
    { Id: string
      Input: string
      Forbidden: string list }

let private themeCssCases: Lazy<ThemeCssCase list> =
    lazy
        (let root = Fuaran.Tests.CorpusRoot.find ()
         let path = Path.Combine(root, "sanitization", "manifest.json")
         use doc = JsonDocument.Parse(File.ReadAllText path)

         let str (el: JsonElement) (name: string) =
             match el.TryGetProperty name with
             | true, v -> v.GetString() |> Option.ofObj |> Option.defaultValue ""
             | _ -> ""

         let cases =
             [ for g in doc.RootElement.GetProperty("groups").EnumerateArray() do
                   if str g "id" = "theme-css" then
                       for c in g.GetProperty("cases").EnumerateArray() do
                           { Id = str c "id"
                             Input = str c "input"
                             Forbidden =
                               match c.TryGetProperty "forbiddenPattern" with
                               | true, arr ->
                                   [ for p in arr.EnumerateArray() do
                                         match p.GetString() |> Option.ofObj with
                                         | Some s -> s
                                         | None -> () ]
                               | _ -> [] } ]

         if List.isEmpty cases then
             failwithf "the sanitization corpus at %s carries no theme-css case" path

         cases)

/// A hostile case names what must not survive; a legitimate one names nothing.
let private hostileCases () =
    themeCssCases.Force() |> List.filter (fun c -> not (List.isEmpty c.Forbidden))

let private legitimateCases () =
    themeCssCases.Force() |> List.filter (fun c -> List.isEmpty c.Forbidden)

/// The emitted RULE — everything after the generator's own header comment,
/// which is the one `/*` the emitter writes itself.
let private ruleOf (css: string) : string =
    let headerEnd = css.IndexOf "*/\n"

    if headerEnd < 0 then
        failtest "the bridge lost its header comment"

    css.Substring(headerEnd + 3)

let private forbiddenIn (label: string) (css: string) (c: ThemeCssCase) : string list =
    let rule = ruleOf css

    c.Forbidden
    |> List.filter (fun p -> Regex.IsMatch(rule, p, RegexOptions.IgnoreCase))
    |> List.map (fun p -> $"{c.Id} [{label}]: the emitted rule matches forbidden pattern %A{p}")

/// `brownfield` with the brand accent's VALUE replaced.
let private withBrandValue (value: string) : ThemeManifest =
    { brownfield with
        Tokens =
            brownfield.Tokens
            |> List.map (fun t ->
                if t.Name = "color-brand" then
                    { t with Value = value }
                else
                    t) }

/// `brownfield` with one more token, bound to the Warning tone, whose NAME is `name`.
let private withWarningName (name: string) : ThemeManifest =
    { brownfield with
        Tokens =
            brownfield.Tokens
            @ [ { Name = name
                  Type = "color"
                  Value = "#b45309"
                  Description = None
                  Role = None } ]
        Roles =
            brownfield.Roles
            @ [ { Role = ManifestRole.Tone ToneVariant.Warning
                  TokenName = name } ] }

let private sha256 (s: string) : string =
    SHA256.HashData(Encoding.UTF8.GetBytes s)
    |> Array.map (fun b -> b.ToString "x2")
    |> String.concat ""

let private literalTones =
    { BridgeOptions.tonesOnly with
        Mode = EmitMode.Literal }

/// `withWarningName name`, plus one more token no role binds, named `name + "-u"`,
/// so the name reaches the mapped (literal) or refused (reference) table AND the
/// unused table.
let private withWarningAndUnusedName (name: string) : ThemeManifest =
    let m = withWarningName name

    { m with
        Tokens =
            m.Tokens
            @ [ { Name = name + "-u"
                  Type = "color"
                  Value = "#000000"
                  Description = None
                  Role = None } ] }

/// Lines as a Markdown or terminal reader sees them: CR, LF and CRLF all end one.
let private linesOf (s: string) : string list =
    Regex.Split(s, "\r\n|\r|\n") |> List.ofArray

/// A table row's cells, split on the pipes GFM treats as delimiters: every `|`
/// not preceded by a backslash, even inside a code span.
let private cellsOf (row: string) : string list =
    let cells = ResizeArray<string>()
    let current = StringBuilder()

    for i in 0 .. row.Length - 1 do
        if row[i] = '|' && (i = 0 || row[i - 1] <> '\\') then
            cells.Add(current.ToString())
            current.Clear() |> ignore
        else
            current.Append(row[i]) |> ignore

    cells.Add(current.ToString())
    // The leading and trailing pipes open and close the row.
    cells |> Seq.toList |> List.tail |> List.take (cells.Count - 2)

/// `true` when a cell opening with a backtick is ONE code span: it ends with the
/// opening run, and no run of that length occurs inside.
let private isOneCodeSpan (cell: string) : bool =
    let c = cell.Trim ' '
    let opening = c.Length - c.TrimStart('`').Length
    let closing = c.Length - c.TrimEnd('`').Length

    opening < c.Length
    && opening = closing
    && Regex.Matches(c.Substring(opening, c.Length - 2 * opening), "`+")
       |> Seq.forall (fun m -> m.Length <> opening)

/// Every way the Markdown report's structure can be broken: a line that is not a
/// heading, a bullet, a blank or a table row; a table that does not open with a
/// header and a delimiter row; a row whose cell count differs from its header's;
/// and a code-span cell that closes early.
let private markdownShapeFailures (md: string) : string list =
    let lines = linesOf md

    let blocks =
        lines
        |> List.fold
            (fun (acc: string list list) line ->
                match acc with
                | (h :: _ as block) :: rest when line.StartsWith "|" && h.StartsWith "|" -> (line :: block) :: rest
                | _ -> [ line ] :: acc)
            []
        |> List.map List.rev
        |> List.rev

    [ for line in lines do
          if not (line = "" || line.StartsWith "#" || line.StartsWith "- " || line.StartsWith "|") then
              $"a line outside every table and heading: %A{line}"
      for block in blocks do
          match block with
          | header :: rest when header.StartsWith "|" ->
              let width = List.length (cellsOf header)

              match rest with
              | delimiter :: _ when delimiter.StartsWith "| ---" -> ()
              | _ -> $"a table row with no header above it: %A{header}"

              for row in block do
                  let cells = cellsOf row

                  if List.length cells <> width then
                      $"a row with {List.length cells} cells under a {width}-cell header: %A{row}"

                  for cell in cells do
                      if cell.Trim(' ').StartsWith "`" && not (isOneCodeSpan cell) then
                          $"a code span closed early: %A{cell} in %A{row}"
          | _ -> () ]

/// Caller-supplied names that each break a raw code-span cell one way.
let private hostileReportNames =
    [ "pipe", "color|brand"
      "backtick then HTML", "color`<img src=x onerror=alert(1)>"
      "line feed then a forged row", "color\n| forged | row |"
      "carriage return", "color\r# forged heading"
      "backtick runs", "``a`b```"
      "empty", "" ]

[<Tests>]
let unsafeInputTests =
    testList
        "ThemeBridge — unsafe input (Phase 3091)"
        [ test "literal mode: a hostile token value never reaches the stylesheet" {
              let failures =
                  hostileCases ()
                  |> List.collect (fun c ->
                      let result = ThemeBridge.emitCss (withBrandValue c.Input) literalTones

                      [ yield! forbiddenIn "literal value" result.Css c
                        if not (result.Css.Contains "--fuaran-tone-success-fg: #16a34a;") then
                            $"{c.Id}: the safe neighbouring declaration was dropped"
                        if result.Css.Contains "--fuaran-tone-brand-fg" then
                            $"{c.Id}: the refused variable was still declared"
                        if
                            result.Coverage.Refused
                            <> [ { FuaranVar = "--fuaran-tone-brand-fg"
                                   HostToken = "color-brand"
                                   Reason = RefusalReason.UnsafeValue
                                   ReferenceDefault = "#1d4ed8"
                                   Family = ContractFamily.Tones } ]
                        then
                            $"{c.Id}: the coverage report does not name the refused token: %A{result.Coverage.Refused}"
                        if result.Coverage.Mapped |> List.exists (fun m -> m.HostToken = "color-brand") then
                            $"{c.Id}: the refused token is also reported mapped" ])

              Expect.isEmpty failures (String.concat "\n" failures)
          }

          test "reference mode: a hostile token name never reaches the stylesheet" {
              let failures =
                  hostileCases ()
                  |> List.collect (fun c ->
                      let result = ThemeBridge.emitCss (withWarningName c.Input) BridgeOptions.tonesOnly

                      [ yield! forbiddenIn "reference name" result.Css c
                        if not (result.Css.Contains "--fuaran-tone-brand-fg: var(--color-brand);") then
                            $"{c.Id}: the safe neighbouring declaration was dropped"
                        if result.Css.Contains "--fuaran-tone-warning-fg" then
                            $"{c.Id}: the refused variable was still declared"
                        if
                            result.Coverage.Refused
                            <> [ { FuaranVar = "--fuaran-tone-warning-fg"
                                   HostToken = c.Input
                                   Reason = RefusalReason.InvalidName
                                   ReferenceDefault = "#b45309"
                                   Family = ContractFamily.Tones } ]
                        then
                            $"{c.Id}: the coverage report does not name the refused token"
                        if List.contains c.Input result.Coverage.UnusedHostTokens then
                            $"{c.Id}: the refused token is also reported unused" ])

              Expect.isEmpty failures (String.concat "\n" failures)
          }

          test "a hostile scope selector emits nothing" {
              for c in hostileCases () do
                  let options =
                      { BridgeOptions.tonesOnly with
                          Scope = c.Input }

                  Expect.equal
                      (ThemeBridge.tryEmitCss brownfield options)
                      (Error BridgeError.UnsafeScope)
                      $"{c.Id}: tryEmitCss refuses the scope"

                  let raised =
                      try
                          ThemeBridge.emitCss brownfield options |> ignore
                          None
                      with BridgeRefused e ->
                          Some e

                  Expect.equal raised (Some BridgeError.UnsafeScope) $"{c.Id}: emitCss raises the same typed error"
          }

          test "a blank scope selector emits nothing" {
              for scope in [ ""; "   " ] do
                  Expect.equal
                      (ThemeBridge.tryEmitCss
                          brownfield
                          { BridgeOptions.tonesOnly with
                              Scope = scope })
                      (Error BridgeError.UnsafeScope)
                      $"%A{scope} is refused"
          }

          test "an ordinary scope selector is admitted unchanged" {
              for scope in
                  [ ":root"
                    ".themed-region"
                    "#app"
                    "[data-theme=\"dark\"]"
                    ":root, .dark main" ] do
                  match
                      ThemeBridge.tryEmitCss
                          brownfield
                          { BridgeOptions.tonesOnly with
                              Scope = scope }
                  with
                  | Ok result -> Expect.stringContains result.Css $"\n{scope} {{\n" $"%A{scope} opens the block"
                  | Error e -> failtest $"%A{scope} was refused: %A{e}"
          }

          test "reference mode: a custom-property name survives normalisation" {
              for name, var in
                  [ "--Brand.Accent", "var(--brand-accent)"
                    "color_brand_2", "var(--color_brand_2)"
                    "couleur-\u00e9lev\u00e9e", "var(--couleur-\u00e9lev\u00e9e)"
                    "2xl", "var(--2xl)" ] do
                  let result = ThemeBridge.emitCss (withWarningName name) BridgeOptions.tonesOnly
                  Expect.stringContains result.Css $"--fuaran-tone-warning-fg: {var};" $"%A{name} is written"
                  Expect.isEmpty result.Coverage.Refused $"%A{name} is not refused"
          }

          test "reference mode: a name that normalises to nothing is refused" {
              let result = ThemeBridge.emitCss (withWarningName "--") BridgeOptions.tonesOnly
              Expect.isFalse (result.Css.Contains "var(--)") "no empty reference"

              Expect.equal
                  (result.Coverage.Refused |> List.map _.Reason)
                  [ RefusalReason.InvalidName ]
                  "named as refused"
          }

          test "a refused entry is named in both coverage renderings" {
              let result =
                  ThemeBridge.emitCss (withBrandValue "red; } body { color: red }") literalTones

              let console = CoverageReport.toConsole result.Coverage
              let md = CoverageReport.toMarkdown result.Coverage

              Expect.stringContains console "3 mapped, 1 refused, 17 fell back" "the console headline counts it"

              Expect.stringContains
                  console
                  "  refused   --fuaran-tone-brand-fg -> color-brand (unsafe value; reference default #1d4ed8)"
                  "the console names the token and the reason"

              Expect.stringContains md "### Refused host tokens" "the Markdown report has the table"

              Expect.stringContains
                  md
                  "| `--fuaran-tone-brand-fg` | `color-brand` | unsafe value | `#1d4ed8` |"
                  "the Markdown row names the token and the reason"

              Expect.isFalse (console.Contains "body {") "the console never carries the refused value"
              Expect.isFalse (md.Contains "body {") "the Markdown report never carries the refused value"
          }

          test "the Markdown report keeps its shape whatever a host token is named" {
              // Literal mode maps the name unvalidated; reference mode refuses it.
              // Both modes also report the `-u` twin as unused.
              for mode, options, baselineName in
                  [ "literal", literalTones, "color-warning"
                    "reference", BridgeOptions.tonesOnly, "bad name" ] do
                  let baseline =
                      ThemeBridge.emitCss (withWarningAndUnusedName baselineName) options
                      |> fun r -> CoverageReport.toMarkdown r.Coverage

                  Expect.isEmpty (markdownShapeFailures baseline) $"{mode}: the baseline is well formed"

                  for label, name in hostileReportNames do
                      let result = ThemeBridge.emitCss (withWarningAndUnusedName name) options
                      let md = CoverageReport.toMarkdown result.Coverage

                      Expect.isEmpty (markdownShapeFailures md) $"{mode}, {label}: the report is well formed"

                      Expect.equal
                          (List.length (linesOf md))
                          (List.length (linesOf baseline))
                          $"{mode}, {label}: the report has the baseline's lines, no more"
          }

          test "an empty host token name renders as an empty cell" {
              let md =
                  ThemeBridge.emitCss (withWarningName "") literalTones
                  |> fun r -> CoverageReport.toMarkdown r.Coverage

              Expect.stringContains md "| `--fuaran-tone-warning-fg` |  | `#b45309` |" "an empty cell"
          }

          test "literal mode: a value with a backtick and a pipe stays in its cell" {
              let value = "x`y|z"
              let result = ThemeBridge.emitCss (withBrandValue value) literalTones

              Expect.exists
                  result.Coverage.Mapped
                  (fun m -> m.Rhs = value)
                  "the value passes the stylesheet floor, so the case is not vacuous"

              let md = CoverageReport.toMarkdown result.Coverage

              let baseline =
                  CoverageReport.toMarkdown (ThemeBridge.emitCss brownfield literalTones).Coverage

              Expect.isEmpty (markdownShapeFailures md) "the report is well formed"
              Expect.equal (List.length (linesOf md)) (List.length (linesOf baseline)) "no line added"
              Expect.stringContains md "| ``x`y\\|z`` |" "the value is one escaped code span"
          }

          test "the console report gains no line from a name with a line ending" {
              for options in [ literalTones; BridgeOptions.tonesOnly ] do
                  let baseline =
                      CoverageReport.toConsole
                          (ThemeBridge.emitCss (withWarningAndUnusedName "bad name") options).Coverage

                  for name in [ "color\n  mapped    forged"; "color\r\nforged"; "color\rforged" ] do
                      let console =
                          CoverageReport.toConsole
                              (ThemeBridge.emitCss (withWarningAndUnusedName name) options).Coverage

                      Expect.equal
                          (List.length (linesOf console))
                          (List.length (linesOf baseline))
                          $"%A{name}: no forged line"
          }

          test "literal mode: a legitimate value survives verbatim" {
              for c in legitimateCases () do
                  let result = ThemeBridge.emitCss (withBrandValue c.Input) literalTones
                  Expect.stringContains result.Css $"--fuaran-tone-brand-fg: {c.Input};" $"{c.Id} survives"
          }

          test "a bridge from the existing safe fixtures is byte-identical to the one emitted before the change" {
              // SHA-256 of `Css`, and of both coverage renderings, recorded from the
              // emitter at f6fb0d95 (before Phase 3091) over the fixtures this file
              // and the package's example manifest already carry.
              // Phase 3220 moved the reference default for `tone-subdued-fg` from #6b7280
              // to #636b79, so the coverage reports of the manifests that leave it unmapped
              // (brownfield, empty) name the new fallback: their console and Markdown hashes
              // moved, and every stylesheet hash stayed as it was.
              let example =
                  match
                      Decode.decode (
                          File.ReadAllText(
                              Path.Combine(
                                  __SOURCE_DIRECTORY__,
                                  "..",
                                  "Fuaran.UI.ThemeManifest",
                                  "example-theme.manifest.json"
                              )
                          )
                      )
                  with
                  | Ok m -> m
                  | Error e -> failwithf "the example manifest does not decode: %s" e

              let pins =
                  [ "brownfield, reference, all families",
                    brownfield,
                    BridgeOptions.defaults,
                    "0d8210e55bd8ff354f2392d6e3023702ac650b47aa9619c0f89ec6a0ac456d0b",
                    "f7c20b90aea34ae4f0121052eba0e73a240794516f5983ac0533dfd0c3f16d43",
                    "4380b4c48a80d6dd804eb6afd13e77f4afdaf7a39773035d9f4850115aa98bfe"
                    "brownfield, literal, all families",
                    brownfield,
                    { BridgeOptions.defaults with
                        Mode = EmitMode.Literal },
                    "ca38950c318d528ae796822cc84520ca5b5820845e75cb1e3aeed26526fc7fac",
                    "f7c20b90aea34ae4f0121052eba0e73a240794516f5983ac0533dfd0c3f16d43",
                    "51cee67064667070014a67d588b888624da23e1b067ec61b7ce6099bdc0259fd"
                    "brownfield, reference, tones, scoped",
                    brownfield,
                    { BridgeOptions.tonesOnly with
                        Scope = ".themed-region" },
                    // Phase 3103 updated the header comment from `:root` to `{options.Scope}`,
                    // moving only this scoped CSS hash from f6fb0d95's 5f875b2f...; all five
                    // `:root` CSS hashes below remain byte-identical to f6fb0d95.
                    "2a7e53713b966fee382bc7859eea28f9c675598870f665f3c3ce753239f2ffec",
                    "913c87c9a54a4830ec39cbc2dbd5bc2167b6e91924faa32e43ef2c0ce9f75703",
                    "de82ed9509e50c381e8c2aaa2da40f4525253f69cdf36384e295eda8bd5aff6d"
                    "example manifest, reference",
                    example,
                    BridgeOptions.defaults,
                    "533802fd177e304d1b44a62a5eff1896aa2df79a6749c55536729aa82d3cb24e",
                    "5a5cad212eaa1fb610667f38fb8798920c1115b25f40d7cc9f6d24705ec113d0",
                    "f5aa055e680c69433dfa2e3cf5d1377b7404149e2ddc9d3e220e238fd0648741"
                    "example manifest, literal",
                    example,
                    { BridgeOptions.defaults with
                        Mode = EmitMode.Literal },
                    "b5d6ea262d7fd0bc9896efa54b3b981c437eff34241a381751fafe53763b149e",
                    "5a5cad212eaa1fb610667f38fb8798920c1115b25f40d7cc9f6d24705ec113d0",
                    "e3bb54798a52efb1e8a8aecdcdf4b7f35490835eeb6e307573bf0d88f5783500"
                    "empty manifest",
                    ThemeManifest.empty,
                    BridgeOptions.defaults,
                    "120451b34b2d153b0acf065454d3c82e387385bb0c2d7752959ac5aa68217c83",
                    "72242e639efdd6f8240bf59f8f30b8ebf5e56f1d4a74dba6ef33d2c90ee9dad0",
                    "3e7edf71685f1d62018f4091f1dc057262dd6b9f21ced6aed56d14eac8a4607d" ]

              for name, manifest, options, css, console, markdown in pins do
                  let result = ThemeBridge.emitCss manifest options
                  Expect.equal (sha256 result.Css) css $"{name}: the stylesheet"
                  Expect.equal (sha256 (CoverageReport.toConsole result.Coverage)) console $"{name}: the console report"

                  Expect.equal
                      (sha256 (CoverageReport.toMarkdown result.Coverage))
                      markdown
                      $"{name}: the Markdown report"
          } ]

[<Tests>]
let verifyAndScopeHeaderTests =
    testList
        "ThemeBridge — refused verify values and scoped header (Phase 3103)"
        [ test "verify skips a refused literal on a tone role and judges the reference default instead" {
              let manifest =
                  { withBrandValue "#ffffff;x" with
                      Invariants = [ Invariant.create (InvariantKind.ContrastFloor("Brand", 4.5)) ] }

              let bridge, verification = ThemeBridge.emitAndVerify manifest literalTones

              Expect.equal
                  (bridge.Coverage.Refused |> List.map _.FuaranVar)
                  [ "--fuaran-tone-brand-fg" ]
                  "the unsafe literal is refused by the emitter"

              match verification.ContrastChecks with
              | [ c ] ->
                  Expect.equal c.Foreground (Some "#1d4ed8") "the sheet leaves the reference default in place"
                  Expect.equal c.Background (Some "#eff6ff") "the brand bg reference default is used"
                  Expect.equal c.Status CheckStatus.Passed "the reference default pair passes 4.5:1"
              | other -> failtest $"expected one contrast check, got %A{other}"
          }

          test
              "verify skips a refused literal on a named role bound to a contract stem and falls back to its reference default" {
              let manifest =
                  { withBrandValue "#000000{}" with
                      Tokens =
                          [ { Name = "ink"
                              Type = "color"
                              Value = "#ffffff;x"
                              Description = None
                              Role = None }
                            { Name = "paper"
                              Type = "color"
                              Value = "#ffffff"
                              Description = None
                              Role = None } ]
                      Roles =
                          [ { Role = ManifestRole.Named "body-text"
                              TokenName = "ink" }
                            { Role = ManifestRole.Named "page-surface"
                              TokenName = "paper" } ]
                      Invariants = [ Invariant.create (InvariantKind.ContrastFloor("body-text", 7.0)) ] }

              let verification = ThemeBridge.verify manifest

              match verification.ContrastChecks with
              | [ c ] ->
                  Expect.equal c.Foreground (Some "#1f2937") "body-text maps to tone-default-fg reference default"
                  Expect.equal c.Background (Some "#ffffff") "page-surface uses its safe token"
                  Expect.equal c.Status CheckStatus.Passed "reference-default ink on white clears 7.0:1"
              | other -> failtest $"expected one contrast check, got %A{other}"
          }

          test "verify resolves an unbound named role with a refused literal to None (Indeterminate)" {
              let manifest =
                  { ThemeManifest.empty with
                      Tokens =
                          [ { Name = "badge-ink"
                              Type = "color"
                              Value = "#ffffff;x"
                              Description = None
                              Role = None }
                            { Name = "paper"
                              Type = "color"
                              Value = "#000000"
                              Description = None
                              Role = None } ]
                      Roles =
                          [ { Role = ManifestRole.Named "badge-text"
                              TokenName = "badge-ink" }
                            { Role = ManifestRole.Named "page-surface"
                              TokenName = "paper" } ]
                      Invariants = [ Invariant.create (InvariantKind.ContrastFloor("badge-text", 4.5)) ] }

              let verification = ThemeBridge.verify manifest

              match verification.ContrastChecks with
              | [ c ] ->
                  Expect.equal c.Foreground None "refused unbound named role yields no foreground value"
                  Expect.equal c.Background (Some "#000000") "safe page-surface resolves"
                  Expect.equal c.Ratio None "no ratio computed from a refused value"

                  match c.Status with
                  | CheckStatus.Indeterminate _ -> ()
                  | other -> failtest $"expected Indeterminate, got %A{other}"
              | other -> failtest $"expected one contrast check, got %A{other}"
          }

          test "header comment names the scope when Scope is not :root" {
              let result =
                  ThemeBridge.emitCss
                      brownfield
                      { BridgeOptions.tonesOnly with
                          Scope = ".themed-region" }

              Expect.stringContains
                  result.Css
                  "   Load AFTER fuaran-reference.css so this .themed-region block overrides the defaults."
                  "header names the non-root scope"

              Expect.isFalse (result.Css.Contains "this :root block") "header does not hardcode :root for scoped output"

              Expect.equal
                  (sha256 (result.Css.Replace("this .themed-region block", "this :root block")))
                  "5f875b2f1abfdc57ea5002c446562bef9a60e73e7eb9bd9cab6946a3bda4b03a"
                  "only the scope name in the header comment changed relative to f6fb0d95"
          }

          test "verify skips a refused page-surface value and falls back to the tone-default-bg reference default" {
              let manifest =
                  { ThemeManifest.empty with
                      Tokens =
                          [ { Name = "ink"
                              Type = "color"
                              Value = "#1f2937"
                              Description = None
                              Role = None }
                            { Name = "paper"
                              Type = "color"
                              Value = "#000000; body { color: red }"
                              Description = None
                              Role = None } ]
                      Roles =
                          [ { Role = ManifestRole.Named "body-text"
                              TokenName = "ink" }
                            { Role = ManifestRole.Named "page-surface"
                              TokenName = "paper" } ]
                      Invariants = [ Invariant.create (InvariantKind.ContrastFloor("body-text", 7.0)) ] }

              let verification = ThemeBridge.verify manifest

              match verification.ContrastChecks with
              | [ c ] ->
                  Expect.equal c.Foreground (Some "#1f2937") "safe ink resolves"
                  Expect.equal c.Background (Some "#ffffff") "refused page-surface falls back to tone-default-bg"
                  Expect.equal c.Status CheckStatus.Passed "safe ink on reference white passes 7.0:1"
              | other -> failtest $"expected one contrast check, got %A{other}"
          }

          test "a scope that could close the header comment early is refused and emits nothing" {
              for badScope in [ ".themed */ body"; "[data-x=\"*/\"]"; "*/ .x /*" ] do
                  let options =
                      { BridgeOptions.tonesOnly with
                          Scope = badScope }

                  Expect.equal
                      (ThemeBridge.tryEmitCss brownfield options)
                      (Error BridgeError.UnsafeScope)
                      $"%A{badScope}: tryEmitCss refuses the scope"

                  let raised =
                      try
                          ThemeBridge.emitCss brownfield options |> ignore
                          None
                      with BridgeRefused e ->
                          Some e

                  Expect.equal raised (Some BridgeError.UnsafeScope) $"%A{badScope}: emitCss raises UnsafeScope"
          } ]

[<Tests>]
let catalogueCompletionAndDtcgExtensionsTests =
    // Expected stems matching `Theme.toCssVariables Defaults.theme` (160 stems)
    // plus Phase 3152's two §1.4b `on-solid` hooks = 162 stems total.
    let toneNames =
        [ "default"; "subdued"; "brand"; "success"; "warning"; "critical"; "info" ]

    let stateNames = [ "hover"; "focus"; "active"; "disabled" ]
    let slots = [ "bg"; "fg"; "border" ]

    let idleToneStems =
        [ for t in toneNames do
              for s in slots -> $"tone-{t}-{s}" ]

    let fontStems =
        [ "text-xs"
          "text-sm"
          "text-base"
          "text-lg"
          "text-xl"
          "text-2xl"
          "text-3xl"
          "font-weight-regular"
          "font-weight-medium"
          "font-weight-semibold"
          "font-weight-bold"
          "line-height-tight"
          "line-height-normal"
          "line-height-relaxed" ]

    let spacingStems =
        [ "space-xs"
          "space-sm"
          "space-md"
          "space-lg"
          "space-xl"
          "radius-sm"
          "radius-md"
          "radius-lg"
          "radius-full"
          "border-width"
          "button-pad-y"
          "button-pad-x" ]

    let breakpointStems = [ "breakpoint-sm"; "breakpoint-md"; "breakpoint-lg" ]

    let interactionStems =
        [ for st in stateNames do
              for t in toneNames do
                  for sl in slots -> $"tone-{t}-{st}-{sl}" ]

    let focusRingStems =
        [ "focus-ring-color"
          "focus-ring-width"
          "focus-ring-offset"
          "focus-ring-style" ]

    let tabStems =
        [ "tab-padding-y"
          "tab-padding-x"
          "tab-indicator-color"
          "tab-indicator-height"
          "tab-text-color"
          "tab-text-active-color"
          "tab-text-hover-color" ]

    let segmentedStems =
        [ "segmented-bg"
          "segmented-active-bg"
          "segmented-active-fg"
          "segmented-divider-color" ]

    let chartStems =
        [ for i in 1..8 do
              $"chart-series-{i}"
          "chart-positive"
          "chart-negative"
          "chart-neutral" ]

    let onSolidStems = [ "tone-brand-on-solid"; "tone-critical-on-solid" ]

    let expectedAllStems =
        idleToneStems
        @ fontStems
        @ spacingStems
        @ breakpointStems
        @ interactionStems
        @ focusRingStems
        @ tabStems
        @ segmentedStems
        @ chartStems
        @ onSolidStems

    let expectedTonesOnlyStems =
        idleToneStems
        @ interactionStems
        @ focusRingStems
        @ tabStems
        @ segmentedStems
        @ chartStems
        @ onSolidStems

    let stemToDotted (stem: string) : string =
        if stem.EndsWith "-on-solid" then
            stem.Substring(0, stem.Length - "-on-solid".Length).Replace('-', '.')
            + ".on-solid"
        elif stem.StartsWith "font-weight-" then
            "font-weight." + stem.Substring("font-weight-".Length)
        elif stem.StartsWith "line-height-" then
            "line-height." + stem.Substring("line-height-".Length)
        elif stem.StartsWith "button-pad-" then
            "button-pad." + stem.Substring("button-pad-".Length)
        elif stem.StartsWith "border-width" then
            stem
        elif stem.StartsWith "focus-ring-" then
            "focus.ring." + stem.Substring("focus-ring-".Length)
        elif stem.StartsWith "tab-" then
            "tab." + stem.Substring("tab-".Length)
        elif stem.StartsWith "segmented-" then
            "segmented." + stem.Substring("segmented-".Length)
        elif stem.StartsWith "chart-series-" then
            "chart.series." + stem.Substring("chart-series-".Length)
        else
            stem.Replace('-', '.')

    let fullManifest (valueFor: string -> string) : ThemeManifest =
        { ThemeManifest.empty with
            Tokens =
                expectedAllStems
                |> List.rev // reverse authoring order to prove emission order comes from catalogue
                |> List.map (fun stem ->
                    { Name = stemToDotted stem
                      Type = "color"
                      Value = valueFor stem
                      Description = None
                      Role = None }) }

    testList
        "ThemeBridge — widened private catalogue and DTCG extensions (Phase 3153)"
        [ test
              "full manifest emits all 160 Theme.toCssVariables stems plus 2 on-solid hooks in canonical order (Literal and Reference)" {
              let manifest = fullManifest (fun stem -> $"val-{stem}")

              let literalRes =
                  ThemeBridge.emitCss
                      manifest
                      { BridgeOptions.defaults with
                          Mode = EmitMode.Literal }

              let emittedVars (res: BridgeResult) =
                  res.Coverage.Mapped |> List.map _.FuaranVar

              Expect.equal
                  (emittedVars literalRes)
                  (expectedAllStems |> List.map (fun s -> $"--fuaran-{s}"))
                  "all 162 stems map in canonical order"

              Expect.isEmpty literalRes.Coverage.Fallbacks "no fallbacks when every stem is mapped"
              Expect.isEmpty literalRes.Coverage.Refused "safe synthetic values are admitted"
              Expect.isEmpty literalRes.Coverage.UnusedHostTokens "every declared stem was consumed"

              for stem in expectedAllStems do
                  Expect.stringContains
                      literalRes.Css
                      $"--fuaran-{stem}: val-{stem};"
                      $"literal mode emits --fuaran-{stem}"

              let refRes = ThemeBridge.emitCss manifest BridgeOptions.defaults

              Expect.equal
                  (emittedVars refRes)
                  (expectedAllStems |> List.map (fun s -> $"--fuaran-{s}"))
                  "reference mode maps all 162 stems in the same order"

              for stem in expectedAllStems do
                  Expect.stringContains
                      refRes.Css
                      $"--fuaran-{stem}: var(--{stem});"
                      $"reference mode emits var(--{stem})"
          }

          test
              "BridgeOptions.tonesOnly emits interaction, focus-ring, tab, segmented, chart, and on-solid stems in canonical order" {
              let manifest =
                  { ThemeManifest.empty with
                      Tokens =
                          expectedTonesOnlyStems
                          |> List.rev
                          |> List.map (fun stem ->
                              { Name = stemToDotted stem
                                Type = "color"
                                Value = "#112233"
                                Description = None
                                Role = None }) }

              let res =
                  ThemeBridge.emitCss
                      manifest
                      { BridgeOptions.tonesOnly with
                          Mode = EmitMode.Literal }

              Expect.equal
                  (res.Coverage.Mapped |> List.map _.FuaranVar)
                  (expectedTonesOnlyStems |> List.map (fun s -> $"--fuaran-{s}"))
                  "tonesOnly emits all colour/interaction/tab/segmented/chart/on-solid stems in canonical order"

              Expect.isEmpty res.Coverage.UnusedHostTokens "every tonesOnly token was consumed"
          }

          test
              "new stems route values through EmissionGrammar, report exact reference defaults on refusal, and honour Phase 3103 scope/verify rules" {
              let probePairs =
                  [ "breakpoint.md", "--fuaran-breakpoint-md", "768px"
                    "tone.brand.hover.bg", "--fuaran-tone-brand-hover-bg", "#dbeafe"
                    "tone.critical.active.fg", "--fuaran-tone-critical-active-fg", "#7f1d1d"
                    "tone.info.disabled.border", "--fuaran-tone-info-disabled-border", "#d1d5db"
                    "focus.ring.color", "--fuaran-focus-ring-color", "#93c5fd"
                    "tab.indicator.color", "--fuaran-tab-indicator-color", "var(--fuaran-tone-brand-fg, #1d4ed8)"
                    "segmented.active.bg", "--fuaran-segmented-active-bg", "var(--fuaran-tone-default-bg, #ffffff)"
                    "chart.series.1", "--fuaran-chart-series-1", "#1a86ac"
                    "chart.positive", "--fuaran-chart-positive", "#21a766"
                    "tone.brand.on-solid", "--fuaran-tone-brand-on-solid", "#ffffff"
                    "tone.critical.on-solid", "--fuaran-tone-critical-on-solid", "#ffffff" ]

              let unsafeManifest =
                  { ThemeManifest.empty with
                      Tokens =
                          [ for name, _, _ in probePairs do
                                { Name = name
                                  Type = "color"
                                  Value = "#ffffff; } body { color: red"
                                  Description = None
                                  Role = None }
                            { Name = "safe-brand-fg"
                              Type = "color"
                              Value = "#111111"
                              Description = None
                              Role = None }
                            { Name = "unsafe-brand-bg"
                              Type = "color"
                              Value = "#ffffff;x"
                              Description = None
                              Role = None } ]
                      Roles =
                          [ { Role = ManifestRole.Tone ToneVariant.Brand
                              TokenName = "safe-brand-fg" }
                            { Role = ManifestRole.Named "brand-surface"
                              TokenName = "unsafe-brand-bg" } ]
                      Invariants =
                          [ Invariant.create (InvariantKind.ContrastFloor("Brand", 4.5))
                            Invariant.create (InvariantKind.ContrastFloor("brand-surface", 4.5)) ] }

              let bridge, verification =
                  ThemeBridge.emitAndVerify
                      unsafeManifest
                      { BridgeOptions.defaults with
                          Mode = EmitMode.Literal
                          Scope = ".designer-preview" }

              Expect.stringContains
                  bridge.Css
                  "Load AFTER fuaran-reference.css so this .designer-preview block overrides the defaults."
                  "Phase 3103 scope header names .designer-preview"

              Expect.equal
                  (bridge.Coverage.Refused
                   |> List.map (fun r -> r.FuaranVar, r.ReferenceDefault, r.Reason))
                  (probePairs
                   |> List.map (fun (_, varName, dflt) -> varName, dflt, RefusalReason.UnsafeValue))
                  "every unsafe new stem is refused with its exact Defaults.theme / §1.4b reference default"

              for _, varName, _ in probePairs do
                  Expect.isFalse (bridge.Css.Contains varName) $"refused {varName} is omitted from CSS"

              Expect.equal
                  (ThemeBridge.tryEmitCss
                      unsafeManifest
                      { BridgeOptions.defaults with
                          Scope = ".designer-preview */ body" })
                  (Error BridgeError.UnsafeScope)
                  "Phase 3103 header-comment-closing scope is refused"

              Expect.isTrue
                  (verification.ContrastChecks
                   |> List.exists (fun c ->
                       c.Role = "Brand"
                       && c.Foreground = Some "#111111"
                       && c.Background = Some "#eff6ff"
                       && c.Status = CheckStatus.Passed))
                  "Phase 3103 verify uses safe foreground + reference default background"

              Expect.isTrue
                  (verification.ContrastChecks
                   |> List.exists (fun c ->
                       c.Role = "brand-surface"
                       && c.Foreground = None
                       && match c.Status with
                          | CheckStatus.Indeterminate _ -> true
                          | _ -> false))
                  "Phase 3103 verify skips refused unbound named role"
          }

          test
              "vanilla DTCG and $extensions.fuaran (role, appearance, surface, state, mode) decode and round-trip within WIRE_FORMAT §21.1 limits" {
              let dtcgWithExtensions =
                  """
                  {
                    "tone": {
                      "brand": {
                        "on-solid": {
                          "$type": "color",
                          "$value": "#ffffff",
                          "$description": "Ink on solid brand fill.",
                          "$extensions": {
                            "fuaran": {
                              "role": "brand-on-solid",
                              "appearance": "solid",
                              "surface": "canvas",
                              "state": "idle",
                              "mode": "light"
                            }
                          }
                        },
                        "hover": {
                          "bg": {
                            "$type": "color",
                            "$value": "#dbeafe",
                            "$extensions": {
                              "fuaran": {
                                "role": "brand-hover-bg",
                                "appearance": "subtle",
                                "surface": "chrome",
                                "state": "hover",
                                "mode": "dark"
                              }
                            }
                          }
                        }
                      }
                    },
                    "focus": {
                      "ring": {
                        "color": {
                          "$type": "color",
                          "$value": "#93c5fd"
                        }
                      }
                    }
                  }
                  """

              Expect.isLessThanOrEqual
                  (Encoding.UTF8.GetByteCount dtcgWithExtensions)
                  Decode.limits.MaxDocumentBytes
                  "fixture is within WIRE_FORMAT §21.1 MaxDocumentBytes"

              let decoded =
                  match Decode.decode dtcgWithExtensions with
                  | Ok m -> m
                  | Error e -> failtestf "DTCG with $extensions.fuaran must decode: %s" e

              Expect.isEmpty decoded.Roles "vanilla DTCG wrapper has empty Roles"
              Expect.isEmpty decoded.Invariants "vanilla DTCG wrapper has empty Invariants and alters no InvariantKind"

              match ThemeManifest.tryGetToken "tone.brand.on-solid" decoded with
              | Some t ->
                  Expect.equal t.Value "#ffffff" "on-solid value decoded"
                  Expect.equal t.Role (Some "brand-on-solid") "$extensions.fuaran.role preserved"
              | None -> failtest "tone.brand.on-solid must decode"

              match ThemeManifest.tryGetToken "tone.brand.hover.bg" decoded with
              | Some t ->
                  Expect.equal t.Value "#dbeafe" "hover bg decoded"
                  Expect.equal t.Role (Some "brand-hover-bg") "hover bg role preserved"
              | None -> failtest "tone.brand.hover.bg must decode"

              // Canonical encode -> decode fixpoint preserves decoded tokens without mutating InvariantKind.
              let reencoded = Encode.encode decoded

              let roundTripped =
                  match Decode.decode reencoded with
                  | Ok m -> m
                  | Error e -> failtestf "re-decode must succeed: %s" e

              Expect.equal (Set.ofList roundTripped.Tokens) (Set.ofList decoded.Tokens) "round-trip preserves token set"
              Expect.equal (Encode.encode roundTripped) reencoded "re-encode is byte-identical"

              // Decoded manifest bridges cleanly through ThemeBridge.
              let bridged =
                  ThemeBridge.emitCss
                      roundTripped
                      { BridgeOptions.tonesOnly with
                          Mode = EmitMode.Literal }

              Expect.stringContains bridged.Css "--fuaran-tone-brand-on-solid: #ffffff;" "bridged on-solid"
              Expect.stringContains bridged.Css "--fuaran-tone-brand-hover-bg: #dbeafe;" "bridged hover bg"
              Expect.stringContains bridged.Css "--fuaran-focus-ring-color: #93c5fd;" "bridged focus ring"
          }

          test "no F# XML doc comment across src/ contains a literal JSDoc closing sequence" {
              // Fable 5 emits `///` XML doc comments unescaped inside `/** ... */` JSDoc blocks,
              // so a literal `*` followed by `/` inside a `///` line closes the JSDoc block early
              // and produces syntactically invalid `.fs.js` JavaScript in downstream Vite/Node consumers.
              let closeToken = "*" + "/"
              let srcRoot = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, ".."))

              let offenders =
                  Directory.GetFiles(srcRoot, "*.fs", SearchOption.AllDirectories)
                  |> Array.collect (fun path ->
                      File.ReadAllLines(path)
                      |> Array.mapi (fun idx line -> idx + 1, line.TrimStart())
                      |> Array.choose (fun (lineNo, trimmed) ->
                          if trimmed.StartsWith("///") && trimmed.Contains(closeToken) then
                              Some(sprintf "%s:%d" (Path.GetRelativePath(srcRoot, path)) lineNo)
                          else
                              None))

              Expect.isEmpty (Array.toList offenders) "zero /// lines may contain a literal JSDoc close delimiter"
          } ]
