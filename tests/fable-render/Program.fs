module FableRender.Program

// ============================================================================
//  Phase 2550 — the client render suite's entry point.
//
//  Fable-only. `drive.mjs` sets up a DOM, imports the compiled module, and reads
//  the verdict this publishes; the Fable stage (`tests/fable-laws/fable-check.ps1`)
//  runs `drive.mjs` as a named leg. The project still restores and cracks on
//  .NET (Fable needs that), where it does nothing but say so and fail, so a
//  .NET run can never be mistaken for the suite.
//
//  Two signals, so neither is the only one: `process.exitCode` (Fable drops
//  `main`'s return value, so it is set by hand, as `tests/fable-laws/Program.fs`
//  does) and `globalThis.__fuaranRenderVerdict`, which `drive.mjs` requires to be
//  present and to count at least one test.
// ============================================================================

#if FABLE_COMPILER
open Fable.Core
open Fable.Core.JsInterop
open FableRender.Expecto

let private publish (verdict: Verdict) : unit =
    emitJsStatement (verdict.Tests, verdict.Failed) "globalThis.__fuaranRenderVerdict = { tests: $0, failed: $1 }"

    if verdict.Tests = 0 || verdict.Failed > 0 then
        emitJsStatement () "process.exitCode = 1"

[<Emit("$0.then($1)")>]
let private promiseThen (p: JS.Promise<'a>) (f: 'a -> 'b) : JS.Promise<'b> = jsNative

[<Emit("$0.then($1)")>]
let private promiseBind (p: JS.Promise<'a>) (f: 'a -> JS.Promise<'b>) : JS.Promise<'b> = jsNative

[<Emit("await $0")>]
let private awaitTopLevel (p: JS.Promise<unit>) : unit = jsNative

let private runAll () : JS.Promise<unit> =
    let syncVerdict =
        runTests (
            testList
                "fable-render"
                [ FableRender.SubtreeMemoTests.tests
                  FableRender.RawSinkPropTests.tests
                  FableRender.CustomWrapperTests.tests
                  FableRender.DomMountTests.tests
                  FableRender.DomMountTests.reactiveTests
                  FableRender.ReaderBoundaryRenderTests.tests
                  FableRender.ReaderBoundaryRenderTests.hostContextTests
                  FableRender.GridTransferMountTests.tests
                  FableRender.SecurityHardeningTests.tests
                  FableRender.Phase3179Tests.tests
                  FableRender.Phase3180Tests.tests
                  FableRender.TreeViewMountTests.tests
                  FableRender.ChildTreeTests.tests
                  FableRender.FieldValueWidgetTests.tests
                  FableRender.RatingHitLayerTests.tests
                  FableRender.DrawingCanvasTests.tests
                  FableRender.Charts3DTurnTests.tests
                  FableRender.LocalBindingsSubmitTests.tests
                  FableRender.RecipeExportMountTests.tests
                  FableRender.AgDynamicImportTests.staticTests
                  FableRender.ComputeDynamicImportTests.staticTests
                  FableRender.ChartDynamicImportTests.staticTests ]
        )

    promiseBind (FableRender.AgDynamicImportTests.runAsyncTests ()) (fun agAsyncVerdict ->
        promiseBind (FableRender.ComputeDynamicImportTests.runAsyncTests ()) (fun computeAsyncVerdict ->
            promiseThen (FableRender.ChartDynamicImportTests.runAsyncTests ()) (fun chartAsyncVerdict ->
                let combined =
                    { Tests =
                        syncVerdict.Tests
                        + agAsyncVerdict.Tests
                        + computeAsyncVerdict.Tests
                        + chartAsyncVerdict.Tests
                      Failed =
                        syncVerdict.Failed
                        + agAsyncVerdict.Failed
                        + computeAsyncVerdict.Failed
                        + chartAsyncVerdict.Failed }

                printfn "TOTAL tests=%d failed=%d" combined.Tests combined.Failed
                publish combined)))

do awaitTopLevel (runAll ())
#else
[<EntryPoint>]
let main _ =
    eprintfn "tests/fable-render runs under Fable only: compile it with dotnet fable and run drive.mjs."
    1
#endif
