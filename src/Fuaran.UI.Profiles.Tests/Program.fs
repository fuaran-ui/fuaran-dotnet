module Fuaran.UI.Profiles.Tests.Program

open System.IO
open System.Text
open Expecto
open Fuaran.UI.Profiles

let private emitPublishing () : int =
    let utf8NoBom = UTF8Encoding false

    let profilesDir =
        Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "..", "Fuaran.UI.Profiles", "profiles"))

    let profilePath = Path.Combine(profilesDir, "publishing.profile.json")
    let schemaPath = Path.Combine(profilesDir, "publishing.schema.json")
    let descPath = Path.Combine(profilesDir, "publishing.description.md")

    let raw = File.ReadAllText(profilePath, utf8NoBom)

    match Profile.load raw with
    | Error err ->
        eprintfn "Failed to load publishing.profile.json: %A" err
        1
    | Ok loaded ->
        let canonicalProfile =
            (Profile.encodeDocument (Profile.document loaded) + "\n").Replace("\r\n", "\n")

        let schemaText = (Profile.generateToolSchema loaded).Replace("\r\n", "\n")
        let descText = (Profile.generateDescription loaded).Replace("\r\n", "\n")
        File.WriteAllText(profilePath, canonicalProfile, utf8NoBom)
        File.WriteAllText(schemaPath, schemaText, utf8NoBom)
        File.WriteAllText(descPath, descText, utf8NoBom)
        printfn "Emitted publishing artefacts into %s" profilesDir
        0

[<EntryPoint>]
let main argv =
    if argv |> Array.contains "--emit" then
        emitPublishing ()
    else
        runTestsInAssemblyWithCLIArgs [] argv
