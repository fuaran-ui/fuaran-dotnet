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
                    "e1013db898be4423c25d926fd6f565946e7ee923b8ad9e111c79ee7cafd683f4",
                    "1f4bb5b729e370960c073db9f4206f2f3f33ebf66fca0d2907897d06a84d285d"
                    "brownfield, literal, all families",
                    brownfield,
                    { BridgeOptions.defaults with
                        Mode = EmitMode.Literal },
                    "ca38950c318d528ae796822cc84520ca5b5820845e75cb1e3aeed26526fc7fac",
                    "e1013db898be4423c25d926fd6f565946e7ee923b8ad9e111c79ee7cafd683f4",
                    "c74352491e7267411ed47e7ef8c7cf56910d4a9f67981bde354d46e51128917e"
                    "brownfield, reference, tones, scoped",
                    brownfield,
                    { BridgeOptions.tonesOnly with
                        Scope = ".themed-region" },
                    // Phase 3103 updated the header comment from `:root` to `{options.Scope}`,
                    // moving only this scoped CSS hash from f6fb0d95's 5f875b2f...; all five
                    // `:root` CSS hashes below remain byte-identical to f6fb0d95.
                    "2a7e53713b966fee382bc7859eea28f9c675598870f665f3c3ce753239f2ffec",
                    "bb68c3078e4a3ca7b720c6519c49bfcd0d7fd4b0a3ff3c93a15ac986658a9baf",
                    "b81c488a840ae4a8760546291f6b6f61353007acc1e71f66b4e3f647e4783e69"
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
                    "748a12c77b7f72851d11998f7c61b7c3b6ccb507c192abb5909120a459c00a18",
                    "85c834befc5e2b4f4c2b7238160acf88f99ad0c6d820dae3fa3a92b9023154a8" ]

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
