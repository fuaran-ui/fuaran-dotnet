module Fuaran.UI.Tests.AuthoringPackOrderTests

// The per-family packs of a family whose verdict is the lenient dialect compile from the lenient pack,
// which is itself generated from the canonical pack. `authoring-pack.fsx --write --family all` over a
// lenient pack older than the canonical one used to exit 0 with those variants describing the older
// text. This runs the real script over a scratch copy of the packs with exactly that staleness in it.

open System.Diagnostics
open System.IO
open Expecto
open Fuaran.Tests
open Fuaran.UI.Testing

let private repoRoot =
    lazy
        (match CorpusRoot.tryRepoRoot () with
         | Some root -> root
         | None -> failtest "could not locate the repository root")

let private copyTree (source: string) (target: string) =
    for file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories) do
        let copy = Path.Combine(target, Path.GetRelativePath(source, file))

        match Path.GetDirectoryName copy with
        | null -> ()
        | parent -> Directory.CreateDirectory parent |> ignore

        File.Copy(file, copy)

let private runScript (root: string) (corpus: string) (args: string list) : int * string =
    let script = Path.Combine(root, "docs", "tools", "authoring-pack.fsx")

    let psi =
        ProcessStartInfo(
            "dotnet",
            "fsi" :: script :: args,
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        )

    psi.Environment[CorpusRoot.EnvVarName] <- corpus

    use p =
        match Process.Start psi with
        | null -> failtest "failed to start dotnet fsi"
        | p -> p

    let out = p.StandardOutput.ReadToEndAsync()
    let err = p.StandardError.ReadToEndAsync()
    p.WaitForExit()
    p.ExitCode, out.Result + err.Result

let private contents (dir: string) : (string * string) list =
    Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
    |> Seq.sort
    |> Seq.map (fun file -> Path.GetRelativePath(dir, file), File.ReadAllText file)
    |> Seq.toList

[<Tests>]
let tests =
    testList
        "authoring-pack.fsx — the family packs are written after the lenient pack"
        [ test "a stale lenient pack is refused by name, and nothing is written" {
              match CorpusRoot.tryFind () with
              | None -> skiptest CorpusRoot.AbsentSkipReason
              | Some corpus ->
                  use tmp = TempDir.create "authoring-pack"

                  // Only what the script reads: each of these is in `gate-reads.json`.
                  for source in
                      [ Path.Combine(repoRoot.Value, "docs", "tools")
                        Path.Combine(repoRoot.Value, "docs", "prompt-pack")
                        Path.Combine(repoRoot.Value, "docs", "prompt-pack-lenient")
                        Path.Combine(repoRoot.Value, "docs", "prompt-pack-variants") ] do
                      copyTree source (Path.Combine(tmp.Path, Path.GetRelativePath(repoRoot.Value, source)))

                  File.Copy(
                      Path.Combine(repoRoot.Value, "Directory.Build.props"),
                      Path.Combine(tmp.Path, "Directory.Build.props")
                  )

                  let canonical = Path.Combine(tmp.Path, "docs", "prompt-pack", "system-prompt.md")
                  File.AppendAllText(canonical, "\nA sentence the lenient pack has not seen.\n")

                  let variants = Path.Combine(tmp.Path, "docs", "prompt-pack-variants")
                  let before = contents variants
                  let code, output = runScript tmp.Path corpus [ "--write"; "--family"; "all" ]

                  Expect.equal code 1 (sprintf "the run is refused: %s" output)

                  Expect.stringContains
                      output
                      "Run this first: dotnet fsi docs/tools/authoring-pack.fsx --write --dialect lenient"
                      "the refusal names the command to run first"

                  Expect.equal (contents variants) before "no variant was written"
          } ]
