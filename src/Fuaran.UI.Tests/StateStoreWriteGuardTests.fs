module Fuaran.UI.Tests.StateStoreWriteGuard

// ============================================================================
//  Phase 2702 (t4) — Source-reading invariant: every StateStore write in
//  `Fuaran.UI.Renderer` sits inside the reserved-key guard or the runtime seam.
//
//  `SANITIZATION.md` and `Render.treeStateWriteOutcome` promise that every
//  tree-originated write to the State channel crosses `treeStateWriteOutcome`
//  (Phase 782 / Phase 1550). Phase 1122 added a fifth tree-originated write in
//  the Switch arm that called `StateStore.set` / `(StateStore.forScope _).Set`
//  directly, bypassing the guard until Phase 2702 closed it.
//
//  This test scans every `.fs` source file in `src/Fuaran.UI.Renderer/`
//  (excluding `StateStore.fs`, which defines the store itself) for any call to
//  `StateStore.set`, `StateStore.remove`, or a scoped store's `.Set` / `.Remove`.
//  Every site must appear in the explicit allowlist below — naming its file,
//  enclosing function/arm, and why it is admitted — and every site in `Render.fs`
//  must be enclosed by a call to `treeStateWriteOutcome` / `treeStateWrite` /
//  `stateWrite`. A new unguarded write anywhere in the renderer fails this test.
// ============================================================================

open System
open System.IO
open System.Text.RegularExpressions
open Expecto

type private AdmittedSite =
    { File: string
      Enclosing: string
      ExpectedCount: int
      RequiresGuard: bool
      Reason: string }

/// The closed allowlist of StateStore write sites in `src/Fuaran.UI.Renderer/`.
/// Adding a new site here requires showing that it either sits inside
/// `treeStateWriteOutcome` or is the host-facing runtime seam implementation.
let private admittedSites: AdmittedSite list =
    [ { File = "BrowserRuntime.fs"
        Enclosing = "member _.SetState"
        ExpectedCount = 1
        RequiresGuard = false
        Reason =
          "IFuaranRuntime.SetState host seam implementation (tree-originated Action.SetState crosses treeStateWriteOutcome before calling runtime.SetState)" }
      { File = "Render.Primitives.fs"
        Enclosing = "let switchAdvanceWriter"
        ExpectedCount = 2
        RequiresGuard = true
        Reason =
          "Switch timed-advance and directed-step writer (Phase 2702); routed through treeStateWriteOutcome for root and scoped stores" }
      { File = "Render.Primitives.fs"
        Enclosing = "| CallResultTarget.State key ->"
        ExpectedCount = 2
        RequiresGuard = true
        Reason =
          "Action.Call ... into State target (Phase 782); routed through stateWrite (treeStateWriteOutcome) for root and scoped stores" }
      { File = "Render.Primitives.fs"
        Enclosing = "| Action.SetState("
        ExpectedCount = 1
        RequiresGuard = true
        Reason =
          "Action.SetState guest-scope write (Phase 266 / 782); routed through stateWrite (treeStateWriteOutcome)" }
      { File = "Render.Controls.fs"
        Enclosing = "let writeBackTo"
        ExpectedCount = 4
        RequiresGuard = true
        Reason =
          "Control write-back default (Phase 782); routed through treeStateWrite (treeStateWriteOutcome) for root and scoped stores" } ]

let private stripLineComment (line: string) : string =
    // Strip `//` comments outside string literals.
    let mutable inString = false
    let mutable escaped = false
    let mutable cut = -1
    let mutable i = 0

    while i < line.Length && cut < 0 do
        let c = line[i]

        if inString then
            if escaped then
                escaped <- false
            elif c = '\\' then
                escaped <- true
            elif c = '"' then
                inString <- false
        else if c = '"' then
            inString <- true
        elif c = '/' && i + 1 < line.Length && line[i + 1] = '/' then
            cut <- i

        i <- i + 1

    if cut >= 0 then line.Substring(0, cut) else line

let private stateWritePattern =
    Regex(@"\bStateStore\.(set|remove)\b|StateStore\.forScope\b[^\r\n]*\.(Set|Remove)\b", RegexOptions.Compiled)

let private guardCallPattern =
    Regex(@"\b(treeStateWriteOutcome|treeStateWrite|stateWrite)\b", RegexOptions.Compiled)

let private indentOf (line: string) : int =
    let mutable i = 0

    while i < line.Length && line[i] = ' ' do
        i <- i + 1

    i

let private isInsideGuard (lines: string[]) (lineIdx: int) : bool =
    let writeIndent = indentOf lines[lineIdx]
    let mutable found = false
    let mutable stopped = false
    let mutable i = lineIdx - 1
    let limit = max 0 (lineIdx - 40)

    while i >= limit && not found && not stopped do
        let code = stripLineComment lines[i]
        let trimmed = code.Trim()

        if trimmed.Length > 0 then
            let ind = indentOf code

            if ind < writeIndent && guardCallPattern.IsMatch code then
                found <- true
            elif ind = 0 && (trimmed.StartsWith("let ") || trimmed.StartsWith("type ")) then
                stopped <- true

        i <- i - 1

    found

let private findEnclosing (lines: string[]) (lineIdx: int) (candidates: string list) : string option =
    let mutable found = None
    let mutable i = lineIdx
    let limit = max 0 (lineIdx - 80)

    while i >= limit && found.IsNone do
        let trimmed = (stripLineComment lines[i]).Trim()

        match candidates |> List.tryFind (fun marker -> trimmed.StartsWith(marker)) with
        | Some m -> found <- Some m
        | None -> ()

        i <- i - 1

    found

let private rendererSourceDir () : string =
    match Fuaran.Tests.CorpusRoot.tryRepoRoot () with
    | Some root -> Path.Combine(root, "src", "Fuaran.UI.Renderer")
    | None -> failwithf "the repo root (Fuaran.sln) was not found walking up from %s" AppContext.BaseDirectory

[<Tests>]
let tests =
    testList
        "StateStore write-guard source audit (Phase 2702)"
        [ test "every StateStore write in Fuaran.UI.Renderer is allowlisted and guarded" {
              let dir = rendererSourceDir ()
              Expect.isTrue (Directory.Exists dir) (sprintf "renderer source dir exists: %s" dir)

              let files =
                  Directory.GetFiles(dir, "*.fs", SearchOption.AllDirectories)
                  |> Array.filter (fun p ->
                      not (String.Equals(Path.GetFileName(p), "StateStore.fs", StringComparison.OrdinalIgnoreCase)))
                  |> Array.sort

              let counts = System.Collections.Generic.Dictionary<string * string, int>()
              let violations = ResizeArray<string>()

              for file in files do
                  let rel = Path.GetRelativePath(dir, file).Replace('\\', '/')
                  let lines = File.ReadAllLines file
                  let fileSites = admittedSites |> List.filter (fun s -> s.File = rel)
                  let markers = fileSites |> List.map _.Enclosing

                  for idx = 0 to lines.Length - 1 do
                      let code = stripLineComment lines[idx]

                      if stateWritePattern.IsMatch code then
                          match findEnclosing lines idx markers with
                          | None ->
                              violations.Add(
                                  sprintf
                                      "%s:%d: unallowlisted StateStore write outside admitted sites: %s"
                                      rel
                                      (idx + 1)
                                      (code.Trim())
                              )
                          | Some enclosing ->
                              let site = fileSites |> List.find (fun s -> s.Enclosing = enclosing)

                              if site.RequiresGuard && not (isInsideGuard lines idx) then
                                  violations.Add(
                                      sprintf
                                          "%s:%d (%s): StateStore write is NOT enclosed by treeStateWriteOutcome/treeStateWrite/stateWrite: %s"
                                          rel
                                          (idx + 1)
                                          enclosing
                                          (code.Trim())
                                  )
                              else
                                  let key = rel, enclosing
                                  let prev = if counts.ContainsKey key then counts[key] else 0
                                  counts[key] <- prev + 1

              Expect.isEmpty
                  (List.ofSeq violations)
                  (sprintf "unguarded or unallowlisted StateStore writes found:\n%s" (String.concat "\n" violations))

              for site in admittedSites do
                  let key = site.File, site.Enclosing
                  let actual = if counts.ContainsKey key then counts[key] else 0

                  Expect.equal
                      actual
                      site.ExpectedCount
                      (sprintf
                          "allowlisted site %s :: %s (%s) expected %d write(s), found %d"
                          site.File
                          site.Enclosing
                          site.Reason
                          site.ExpectedCount
                          actual)
          } ]
