/// `docs/tools/dialect-verify.fsx` must `#r` the WHOLE reference closure of what it loads.
///
/// An F# assembly that a listed one references and the list omits is loaded by the script compiler
/// part-way through its parallel import of the others, and that nested load can deadlock: the script
/// then never returns, prints nothing, and the drift check that spawned it is killed at its time limit.
/// A package split upstream is enough to open the gap again, so the list is checked, not trusted.
module Fuaran.UI.JsonDecode.Tests.DialectVerifyReferencesTests

open System
open System.IO
open System.Reflection.Metadata
open System.Reflection.PortableExecutable
open System.Text.RegularExpressions
open Expecto

/// This suite's own output directory: the one the script loads from (its Release build).
let private binDir = AppContext.BaseDirectory

let private references (name: string) : string list =
    use pe = new PEReader(File.OpenRead(Path.Combine(binDir, name + ".dll")))
    let metadata = pe.GetMetadataReader()

    [ for handle in metadata.AssemblyReferences -> metadata.GetString(metadata.GetAssemblyReference(handle).Name) ]

/// Every assembly beside this suite that `names` reach. FSharp.Core comes from the script host.
let private closure (names: string list) : Set<string> =
    let rec go seen pending =
        match pending with
        | [] -> seen
        | name :: rest when Set.contains name seen -> go seen rest
        | name :: rest ->
            let next =
                references name
                |> List.filter (fun r -> r <> "FSharp.Core" && File.Exists(Path.Combine(binDir, r + ".dll")))

            go (Set.add name seen) (next @ rest)

    go Set.empty names

[<Tests>]
let tests =
    testList
        "dialect-verify.fsx references"
        [ test "the script lists every assembly its references reach" {
              match Fuaran.Tests.CorpusRoot.tryRepoRoot () with
              | None -> skiptest "repo root not found from the test binary (Fuaran.sln absent walking up)"
              | Some repoRoot ->
                  let script =
                      File.ReadAllText(Path.Combine(repoRoot, "docs", "tools", "dialect-verify.fsx"))

                  let listed =
                      [ for m in Regex.Matches(script, "(?m)^#r \"(.+)\\.dll\"") -> m.Groups[1].Value ]

                  Expect.isNonEmpty listed "the script's references were found"

                  Expect.isEmpty
                      (Set.difference (closure listed) (set listed))
                      "each of these needs its own #r line in docs/tools/dialect-verify.fsx; loaded implicitly, it can hang the script"
          } ]
