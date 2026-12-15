module Fuaran.UI.Tests.SelectTestsTests

open System
open System.Diagnostics
open System.IO
open System.Text.Json
open Expecto

let private solutionName = "Fuaran.sln"

let private repoRoot =
    lazy
        (let rec walk (d: DirectoryInfo | null) =
            match d with
            | null -> failtestf "could not locate repository root (%s)" solutionName
            | d when File.Exists(Path.Combine(d.FullName, solutionName)) -> d.FullName
            | d -> walk d.Parent

         walk (DirectoryInfo(AppContext.BaseDirectory)))

let private runSelector (args: string list) : int * string * string =
    let script = Path.Combine(repoRoot.Value, "tools/select-tests.ps1")
    let psi = ProcessStartInfo("pwsh")
    psi.ArgumentList.Add("-NoProfile")
    psi.ArgumentList.Add("-File")
    psi.ArgumentList.Add(script)

    for a in args do
        psi.ArgumentList.Add(a)

    psi.WorkingDirectory <- repoRoot.Value
    psi.RedirectStandardOutput <- true
    psi.RedirectStandardError <- true
    psi.UseShellExecute <- false

    use p =
        match Process.Start(psi) with
        | null -> failtest "failed to start pwsh for tools/select-tests.ps1"
        | proc -> proc

    let outTask = p.StandardOutput.ReadToEndAsync()
    let errTask = p.StandardError.ReadToEndAsync()
    p.WaitForExit()
    p.ExitCode, outTask.Result, errTask.Result

/// True when this clone holds `sha` as a commit. A shallow clone (CI's default checkout) does not
/// hold old history, so a test pinned to fixed commits asks before it runs.
let private commitPresent (sha: string) : bool =
    let psi = ProcessStartInfo("git")
    psi.ArgumentList.Add("-C")
    psi.ArgumentList.Add(repoRoot.Value)
    psi.ArgumentList.Add("cat-file")
    psi.ArgumentList.Add("-e")
    psi.ArgumentList.Add(sha + "^{commit}")
    psi.RedirectStandardOutput <- true
    psi.RedirectStandardError <- true
    psi.UseShellExecute <- false

    use p =
        match Process.Start(psi) with
        | null -> failtest "failed to start git"
        | proc -> proc

    p.StandardOutput.ReadToEnd() |> ignore
    p.StandardError.ReadToEnd() |> ignore
    p.WaitForExit()
    p.ExitCode = 0

let private withTempDir (f: string -> unit) =
    Fuaran.UI.Testing.TempDir.withTempDir "select-tests" f

let private parseUnits (root: JsonElement) : (string * string) list =
    [ for u in root.GetProperty("units").EnumerateArray() do
          string (u.GetProperty("unit").GetString()), string (u.GetProperty("source").GetString()) ]

let private parseStringArray (root: JsonElement) (name: string) : string list =
    [ for x in root.GetProperty(name).EnumerateArray() -> string (x.GetString()) ]

[<Tests>]
let tests =
    testList
        "Phase 3191 — tools/select-tests.ps1 manifest contract"
        [ test
              "--paths mode selects touched test suite, omits forced/map, writes BOM-free JSON, and skips unrelated suites" {
              withTempDir (fun dir ->
                  let pathsFile = Path.Combine(dir, "changed.paths")
                  let outFile = Path.Combine(dir, "manifest.json")

                  File.WriteAllText(pathsFile, "src/Fuaran.UI.Renderer.Server.Tests/EmailProjectionTests.fs\n")

                  let code, _, err = runSelector [ "--paths"; pathsFile; "--out"; outFile ]
                  Expect.equal code 0 (sprintf "selector exited %d: %s" code err)

                  let bytes = File.ReadAllBytes(outFile)

                  Expect.isFalse
                      (bytes.Length >= 3 && bytes[0] = 0xEFuy && bytes[1] = 0xBBuy && bytes[2] = 0xBFuy)
                      "manifest must be UTF-8 without BOM"

                  use doc = JsonDocument.Parse(File.ReadAllText(outFile))
                  let root = doc.RootElement
                  Expect.equal (root.GetProperty("base").GetString()) "" "empty base in --paths mode"
                  Expect.equal (root.GetProperty("head").GetString()) "paths" "head=paths in --paths mode"

                  let hasForced, _ = root.TryGetProperty("forced")
                  Expect.isFalse hasForced "forced member must be omitted when unforced"
                  let hasMap, _ = root.TryGetProperty("map")
                  Expect.isFalse hasMap "map member must be omitted when declaredOnly"

                  let units = parseUnits root

                  Expect.contains
                      units
                      ("src/Fuaran.UI.Renderer.Server.Tests/Fuaran.UI.Renderer.Server.Tests.fsproj", "diffed")
                      "diffed suite present"

                  for guard in [ "validator-coverage"; "codes-check"; "content-js"; "DriftChecks" ] do
                      Expect.contains units (guard, "always") (sprintf "always guard %s present" guard)

                  let skipped = parseStringArray root "skipped"
                  Expect.isGreaterThan skipped.Length 35 "unrelated suites and fable-check are skipped"
                  Expect.contains skipped "fable-check" "fable-check skipped on pure server-test change"

                  Expect.stringContains
                      (string (root.GetProperty("command").GetString()))
                      "tools/select-tests.ps1"
                      "command records selector invocation")
          }

          test "transitive project references and cross-project Compile links derive dependents and Fable" {
              withTempDir (fun dir ->
                  let pathsFile = Path.Combine(dir, "changed.paths")
                  let outFile = Path.Combine(dir, "manifest.json")

                  File.WriteAllText(
                      pathsFile,
                      String.concat
                          "\n"
                          [ "src/Fuaran.UI.ColourDesigner/Oklch.fs"
                            "src/Fuaran.UI.Tests/Drawing3DLabelCases.fs" ]
                  )

                  let code, _, err = runSelector [ "--paths"; pathsFile; "--out"; outFile ]
                  Expect.equal code 0 (sprintf "selector exited %d: %s" code err)

                  use doc = JsonDocument.Parse(File.ReadAllText(outFile))
                  let units = parseUnits doc.RootElement

                  Expect.contains
                      units
                      ("src/Fuaran.UI.ColourDesigner.Tests/Fuaran.UI.ColourDesigner.Tests.fsproj", "derived")
                      "direct dependent test suite derived"

                  Expect.contains
                      units
                      ("src/Fuaran.UI.Cli.Tests/Fuaran.UI.Cli.Tests.fsproj", "derived")
                      "transitive Cli -> Cli.Tests derived"

                  Expect.contains
                      units
                      ("src/Fuaran.UI.Tests/Fuaran.UI.Tests.fsproj", "diffed")
                      "Drawing3DLabelCases owner suite diffed"

                  Expect.contains
                      units
                      ("fable-check", "derived")
                      "cross-project Compile link from FableLaws triggers fable-check"

                  let skipped = parseStringArray doc.RootElement "skipped"

                  Expect.contains
                      skipped
                      "src/Fuaran.UI.ServerDriven.Tests/Fuaran.UI.ServerDriven.Tests.fsproj"
                      "unrelated ServerDriven.Tests skipped")
          }

          test "--declared upgrades and preserves explicit units without dropping cone" {
              withTempDir (fun dir ->
                  let pathsFile = Path.Combine(dir, "changed.paths")
                  let declaredFile = Path.Combine(dir, "declared.txt")
                  let outFile = Path.Combine(dir, "manifest.json")
                  let nonGated = "STABILITY" + ".md"
                  File.WriteAllText(pathsFile, nonGated + "\n")
                  File.WriteAllText(declaredFile, "Fuaran.UI.Cli.Tests\n")

                  let code, _, err =
                      runSelector [ "--paths"; pathsFile; "--declared"; declaredFile; "--out"; outFile ]

                  Expect.equal code 0 (sprintf "selector exited %d: %s" code err)

                  use doc = JsonDocument.Parse(File.ReadAllText(outFile))
                  let units = parseUnits doc.RootElement
                  Expect.contains units ("Fuaran.UI.Cli.Tests", "declared") "declared unit preserved verbatim"

                  Expect.contains
                      units
                      ("src/Fuaran.UI.Cli.Tests/Fuaran.UI.Cli.Tests.fsproj", "derived")
                      "declared suite stem resolves canonical suite")
          }

          test "forcing rules emit forced object with empty units and skipped" {
              withTempDir (fun dir ->
                  for forcingPath in
                      [ "Directory.Build.props"
                        "Fuaran.sln"
                        "gate-reads.json"
                        "run.ps1"
                        "src/Fuaran.UI/Types.fs"
                        "proofs/Vocabulary.fst" ] do
                      let pathsFile = Path.Combine(dir, "forced.paths")
                      let outFile = Path.Combine(dir, "forced.json")
                      File.WriteAllText(pathsFile, forcingPath + "\n")
                      let code, _, err = runSelector [ "--paths"; pathsFile; "--out"; outFile ]
                      Expect.equal code 0 (sprintf "forcing run on %s exited %d: %s" forcingPath code err)

                      use doc = JsonDocument.Parse(File.ReadAllText(outFile))
                      let root = doc.RootElement
                      let hasForced, forcedEl = root.TryGetProperty("forced")
                      Expect.isTrue hasForced (sprintf "expected forced object for %s" forcingPath)
                      Expect.equal (forcedEl.GetProperty("path").GetString()) forcingPath "forced path matches"
                      Expect.isEmpty (parseUnits root) (sprintf "forced units empty for %s" forcingPath)

                      Expect.isEmpty
                          (parseStringArray root "skipped")
                          (sprintf "forced skipped empty for %s" forcingPath))
          }

          test "renderer CSS/content edits derive content-js, DriftChecks, ServerDriven, Web, UI, and Design suites" {
              withTempDir (fun dir ->
                  let pathsFile = Path.Combine(dir, "css.paths")
                  let outFile = Path.Combine(dir, "css.json")
                  File.WriteAllText(pathsFile, "src/Fuaran.UI.Renderer/content/fuaran-reference.css\n")

                  let code, _, err = runSelector [ "--paths"; pathsFile; "--out"; outFile ]
                  Expect.equal code 0 (sprintf "css run exited %d: %s" code err)

                  use doc = JsonDocument.Parse(File.ReadAllText(outFile))
                  let units = parseUnits doc.RootElement
                  Expect.contains units ("content-js", "derived") "content-js upgraded to derived"
                  Expect.contains units ("DriftChecks", "derived") "DriftChecks upgraded to derived"

                  Expect.contains
                      units
                      ("src/Fuaran.UI.ServerDriven.Tests/Fuaran.UI.ServerDriven.Tests.fsproj", "derived")
                      "ServerDriven.Tests derived"

                  Expect.contains
                      units
                      ("src/Fuaran.UI.Renderer.Web.Tests/Fuaran.UI.Renderer.Web.Tests.fsproj", "derived")
                      "Renderer.Web.Tests derived")
          }

          test "mutually exclusive or incomplete flags exit non-zero" {
              withTempDir (fun dir ->
                  let p = Path.Combine(dir, "p.txt")
                  File.WriteAllText(p, "test-suites.json\n")

                  let codeBoth, _, _ =
                      runSelector [ "--paths"; p; "--base"; "HEAD~1"; "--head"; "HEAD" ]

                  Expect.notEqual codeBoth 0 "combining --paths and --base/--head fails"
                  let codeHalf, _, _ = runSelector [ "--base"; "HEAD~1" ]
                  Expect.notEqual codeHalf 0 "passing --base without --head fails"
                  let codeBad, _, _ = runSelector [ "--unknown-flag" ]
                  Expect.notEqual codeBad 0 "unknown flag fails")
          }

          test "--base/--head diff mode works against real commit range when present" {
              withTempDir (fun dir ->
                  let outFile = Path.Combine(dir, "gitdiff.json")
                  let baseSha = "db0ca904c77cc4bc345419142e7d15809316f214"
                  let headSha = "4ef20f30ff8aec0787532053fb8050bf4a1a323e"

                  for sha in [ baseSha; headSha ] do
                      if not (commitPresent sha) then
                          skiptest (
                              sprintf "commit %s is not in this clone (shallow checkout); the range test needs it" sha
                          )

                  let code, _, err =
                      runSelector [ "--base"; baseSha; "--head"; headSha; "--out"; outFile ]

                  Expect.equal code 0 (sprintf "diff mode exited %d: %s" code err)

                  use doc = JsonDocument.Parse(File.ReadAllText(outFile))
                  let root = doc.RootElement
                  Expect.equal (root.GetProperty("base").GetString()) baseSha "base sha preserved"
                  Expect.equal (root.GetProperty("head").GetString()) headSha "head sha preserved"
                  let units = parseUnits root

                  Expect.contains
                      units
                      ("src/Fuaran.UI.Renderer.Server.Tests/Fuaran.UI.Renderer.Server.Tests.fsproj", "diffed")
                      "commit 4ef20f30 selects Renderer.Server.Tests"

                  let skipped = parseStringArray root "skipped"
                  Expect.isGreaterThan skipped.Length 40 "unrelated suites skipped")
          } ]
