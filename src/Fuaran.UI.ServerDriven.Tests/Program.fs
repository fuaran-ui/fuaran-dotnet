module Fuaran.UI.ServerDriven.Tests.Program

open Expecto

[<EntryPoint>]
let main argv =
    match argv with
    // Phase 3298: the nesting-limit tests run the grid-edit reader in a child process.
    | [| "--grid-edit-depth-probe"; depth; stackKb |] -> GridEditTests.depthProbe (int depth) (int stackKb)
    | _ -> runTestsInAssemblyWithCLIArgs [] argv
