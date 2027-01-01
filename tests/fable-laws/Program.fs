module FableLaws.Program

// ============================================================================
//  Phase 1488 — the executor. One program, two pipelines.
//
//  Run on .NET (`dotnet run --project`, which is how `test-suites.json` reaches it) it is an
//  ordinary console gate: non-zero exit on any refuted law. Compiled by Fable and run under Node
//  (`fable-check.ps1`) it is the same gate on the transpiled algebra. The two runs emit
//  BYTE-IDENTICAL output when both pipelines agree, which is what lets the runner diff them.
//
//  Output discipline, inherited from `tests/pure-tier-laws/Program.fs` and unchanged here: every
//  line is ASCII, derived only from COUNTS and fixed vocabulary. Nothing echoes tree content,
//  because the two runtimes do not agree about writing arbitrary text to a terminal, and a probe
//  that reported a console-encoding difference as an algebra divergence would be worse than no
//  probe. Refutations are sanitised and capped at the same seam (`TestSupport.sanitise`).
//
//  ONE SEED for the whole harness, so a refutation names a run anyone can reproduce on either
//  pipeline.
// ============================================================================

open FableLaws.TestSupport

/// Fixed. A seed that moved would make a refutation unreproducible and a green run unfalsifiable.
let private seed = 1488

/// Fable does not wire `[<EntryPoint>] main`'s return value to the process exit status: the
/// emitted `Program.js` calls `main` and drops the result, so `node Program.js` exits 0 whatever
/// the harness concluded. A runner that read only that exit code would be permanently green — the
/// same shape of defect as piping `dotnet fable` through `tail` and reading the pipe's status. So
/// it is set explicitly here, and `fable-check.ps1` ALSO asserts on the `TOTAL violations=` line,
/// so neither signal is the only one.
let private setExitCode (code: int) : unit =
#if FABLE_COMPILER
    Fable.Core.JsInterop.emitJsStatement code "process.exitCode = $0"
#else
    ignore code
#endif

[<EntryPoint>]
let main _ =
#if FABLE_COMPILER
    // Phase 3359: FableLaws exercises `BindingResolver` directly without `Fuaran.UI.Renderer`,
    // so register the synchronous reference evaluator explicitly for Law 8 (BoardSnapshotLaw)
    // and Law 15 (FragmentsLaw). Law 26 (GridTextOrderLaw) runs below with the evaluator
    // cleared to prove it carries zero evaluator dependency.
    let fableReferenceEvaluator: Fuaran.UI.Renderer.BindingResolver.IComputeEvaluator =
        { new Fuaran.UI.Renderer.BindingResolver.IComputeEvaluator with
            member _.Prepare(table) = Fuaran.UI.QueryEvaluator.prepare table

            member _.ToTable(prepared) =
                Fuaran.UI.QueryEvaluator.toTable prepared

            member _.EvalPrepared(resolve, env, pipeline, prepared) =
                Fuaran.UI.QueryEvaluator.evalPrepared resolve env pipeline prepared

            member _.EvalPipeline(resolve, env, pipeline, input) =
                Fuaran.UI.QueryEvaluator.evalPipelineWithInEnv resolve env pipeline input

            member _.FormatError(error) =
                Fuaran.UI.QueryEvaluator.errorString error }

    Fuaran.UI.Renderer.BindingResolver.registerComputeEvaluator fableReferenceEvaluator
#endif
    // ---- law 1: the browser merge ----------------------------------------
    let mergeVerdict = Laws.mergeOrderLaws seed 300

    for line in Laws.mergeVerdictLines mergeVerdict do
        printfn "%s" line

    let mergeAdequacy = Laws.mergeAdequacyFailures mergeVerdict

    for line in mergeAdequacy do
        printfn "%s" line

    // ---- law 2: the pinned kit's lane fold, over the tier's witness ------
    let laneResults = Laws.laneFoldResults seed 100

    // The label is the census enrolment name (`Laws.laneFoldFablePort`), so the row in
    // `docs/core-conformance.md`, the code that runs the family, and this gate log all name one
    // thing. Printed identically on both legs — the two outputs are byte-compared.
    for line in renderResults Laws.laneFoldFablePort laneResults do
        printfn "%s" line

    let laneFailures = laneResults |> List.filter (fun r -> not r.Passed) |> List.length

    // ---- law 2b: the base-aware footprint, over the transpiled projection (Phase 2327) ----
    let footprintInResults = Laws.footprintInResults seed 100

    for line in renderResults Laws.footprintInFablePort footprintInResults do
        printfn "%s" line

    let footprintInFailures =
        footprintInResults |> List.filter (fun r -> not r.Passed) |> List.length

    // ---- law 2c: the reconciliation policy is symmetric (Phase 2293) ----
    let reconcileLines, reconcileAsymmetric = Laws.reconcileSymmetry seed 300

    for line in reconcileLines do
        printfn "%s" line

    // ---- law 3: the raw-DEFLATE inflater over a foreign dynamic-Huffman stream ----
    // The block type no host of ours emits and every standard deflater does. Its .NET
    // conformance cross-check sits behind `#if !FABLE_COMPILER` (`System.IO.Compression`
    // does not transpile), so until this line the browser's inflater was uncertified on
    // exactly the input every foreign share link carries.
    let deflateCases = Laws.deflateCases ()

    for line in Laws.deflateLines deflateCases do
        printfn "%s" line

    // ---- law 4: the selection-field projection, on both pipelines ----
    // The one claim in this repo that is ABOUT two runtimes: a text cell in a
    // numeric slot raised on .NET and rendered NaN in the browser, and neither
    // pipeline's own suite could see the other's answer.
    let selectionCases = Laws.selectionFieldCases ()

    for line in Laws.selectionFieldLines selectionCases do
        printfn "%s" line

    // ---- law 5: a Format.DateTime slot never throws, on either pipeline ----
    let dateCases = Laws.dateSentinelCases ()

    for line in Laws.dateSentinelLines dateCases do
        printfn "%s" line

    // ---- law 6: the DAG checkpoint's two refusals, under Node ----
    // The de-fenced DAG stack's Fable-cleanliness was proved once from a
    // scratchpad harness that persisted nothing. The COMPILE half is covered by
    // the derived portability set; this is the RUN half, and it is here rather
    // than in a second entry project because that measurement was made first
    // (see the law's header).
    let checkpointCases = Laws.checkpointCases ()

    for line in Laws.checkpointLines checkpointCases do
        printfn "%s" line

    // ---- law 7: the CellFormat projection, byte-identical on both pipelines ----
    // Phase 1941. The server writes a figure and the browser re-renders it; the
    // runner's line comparison of the two outputs is the parity check.
    let numberFormatCases = Laws.numberFormatCases seed 400

    for line in Laws.numberFormatLines numberFormatCases do
        printfn "%s" line

    // ---- law 8: a board snapshot reproduces the same data on both pipelines ----
    // Phase 1885. The record, its hash and the rendered data are printed, so the
    // runner's line comparison is the cross-host claim.
    let boardSnapshot = BoardSnapshotLaw.boardSnapshotLaw ()

    for line in boardSnapshot.Lines do
        printfn "%s" line

    // ---- law 9: the operable surface and the resolution contract ----
    // Phase 2517. The derived affordances and every recast instruction's outcome
    // are printed, so the runner's line comparison is the cross-host claim.
    let operability = OperabilityLaw.operabilityLaw ()

    for line in operability.Lines do
        printfn "%s" line

    // ---- law 11: the renderer's markdown floor, on both pipelines ----
    // Phase 2010. The U+0130 index defect shows under Fable alone, so the cases the
    // .NET suite pins are run here too.
    let sanitize = SanitizeLaw.sanitizeLaw ()

    for line in sanitize.Lines do
        printfn "%s" line

    // The pinned kit's sanitisation family over the same floor, with the stated limit
    // `SanitizeCases.judge` asserts on .NET.
    let sanitizeKit = SanitizeLaw.sanitizeKitLaw seed 300

    for line in sanitizeKit.Lines do
        printfn "%s" line

    let escape = EscapeLaw.escapeLaw ()

    for line in escape.Lines do
        printfn "%s" line

    // ---- law 13: the tier's float layouts, on both pipelines ----
    // Phase 2318. The AI wire wrote `1e-7` under Fable and `1E-07` on .NET.
    let floatLayout = FloatLayoutLaw.floatLayoutLaw ()

    for line in floatLayout.Lines do
        printfn "%s" line

    // ---- law 14: the DAG batch capability probe, stated per pipeline ----
    // Phase 2117. `DagSinkCapabilities.tryBatch` answers by type test on .NET and
    // `None` under Fable for every sink (the JS runtime carries no interface
    // identity). The expectation differs by pipeline and is asserted on each; the
    // printed line is the same on both, so the byte comparison holds.
    let dagBatchProbeViolations =
        let notCalled () =
            failwith "the probe law never calls the sink"

        let plain =
            { new Fuaran.UI.OpStream.Dag.Abstractions.IDagOpStreamSink<unit> with
                member _.Add _ = notCalled ()
                member _.TryGet(_, _) = notCalled ()
                member _.Head _ = notCalled ()
                member _.TryAdvanceHead(_, _, _) = notCalled ()
                member _.Parents(_, _) = notCalled ()
                member _.Reachable(_, _) = notCalled ()
                member _.Heads _ = notCalled ()
                member _.Records _ = notCalled ()
                member _.Tombstone(_, _) = notCalled ()
                member _.Skeleton _ = notCalled ()
                member _.Streams() = notCalled () }

        let capable =
            { new Fuaran.UI.OpStream.Dag.Abstractions.IDagOpStreamBatchSink<unit> with
                member _.AddAll _ = notCalled ()
                member _.Add _ = notCalled ()
                member _.TryGet(_, _) = notCalled ()
                member _.Head _ = notCalled ()
                member _.TryAdvanceHead(_, _, _) = notCalled ()
                member _.Parents(_, _) = notCalled ()
                member _.Reachable(_, _) = notCalled ()
                member _.Heads _ = notCalled ()
                member _.Records _ = notCalled ()
                member _.Tombstone(_, _) = notCalled ()
                member _.Skeleton _ = notCalled ()
                member _.Streams() = notCalled () }

        let probe (sink: Fuaran.UI.OpStream.Dag.Abstractions.IDagOpStreamSink<unit>) =
            Fuaran.UI.OpStream.Dag.Abstractions.DagSinkCapabilities.tryBatch sink
            |> Option.isSome

#if FABLE_COMPILER
        let capableExpected = false
#else
        let capableExpected = true
#endif
        let checks = [ probe plain = false; probe capable = capableExpected ]
        let held = checks |> List.filter id |> List.length
        printfn "law dag-batch-probe: stated %d/%d" held (List.length checks)
        List.length checks - held

    // ---- law 15: the certified fragments, byte-identical on both pipelines ----
    // Phase 2874. The library is certified on .NET and offered to Fable consumers;
    // the printed wire bytes make the runner's line comparison the claim that a
    // browser builds the tree the certification measured.
    let fragments = FragmentsLaw.fragmentsLaw ()

    for line in fragments.Lines do
        printfn "%s" line

    // ---- law 16: the page layers fold, byte-stable on both pipelines ----
    // Phase 2551. Every page-layers/ vector folded here and held to its verdict;
    // each line carries the digest of the bytes the fold produced.
    let pageLayers = PageLayersLaw.pageLayersLaw ()

    for line in pageLayers.Lines do
        printfn "%s" line

    // ---- law 17: a wrongly-typed ReplaceBinding is refused alike on both pipelines ----
    // Phase 2683. The refusal was an InvalidCastException .NET raised and Fable did
    // not; each line carries the outcome's digest, so the comparison is the claim.
    let bindingType = BindingTypeLaw.bindingTypeLaw ()

    for line in bindingType.Lines do
        printfn "%s" line

    // ---- law 18: the in-process diff emits the same ops on both pipelines ----
    // Phase 2683. A non-Literal TextSource and a CellFormat reach apply as
    // `PropValue.Native`; the emitted op kinds and their digest are the claim.
    let nativeDiff = NativeDiffLaw.nativeDiffLaw ()

    for line in nativeDiff.Lines do
        printfn "%s" line

    // ---- law 19: a step's refusal and diagnostics agree on both pipelines ----
    // Phase 2683. The corpus records the refusal flag only; these lines carry the
    // code, the message and the diagnostics for the harness to compare.
    let programDetail = ProgramDetailLaw.programDetailLaw ()

    for line in programDetail.Lines do
        printfn "%s" line

    // ---- law 20: a theme's number is ECMA text on both pipelines ----
    // Phase 2683. Each case states the text, so either leg strays alone.
    let themeNumber = ThemeNumberLaw.themeNumberLaw ()

    for line in themeNumber.Lines do
        printfn "%s" line

    // ---- law 21 (Phase 3182): ScientificModernism + DesignRecipe v1 agree on both pipelines ----
    let colourDesigner = ColourDesignerLaw.colourDesignerLaw ()

    for line in colourDesigner.Lines do
        printfn "%s" line

    // ---- law 22: a bound text slot over a JVal State value reads as its text ----
    let stateText = StateTextLaw.stateTextLaw ()

    for line in stateText.Lines do
        printfn "%s" line

    // ---- law 23 (Phase 3195): the 3D label edge rule places a label the same way on both pipelines ----
    let drawing3DLabel = Drawing3DLabelLaw.drawing3DLabelLaw ()

    for line in drawing3DLabel.Lines do
        printfn "%s" line

    // ---- law 24: a form control's value over a JVal State value is the field's payload ----
    let fieldValue = FieldValueLaw.fieldValueLaw ()

    for line in fieldValue.Lines do
        printfn "%s" line

    // ---- law 25 (Phase 3131): a chart with three real axes is the same picture on both pipelines ----
    let charts3D = Charts3DLaw.charts3DLaw ()

    for line in charts3D.Lines do
        printfn "%s" line

    // ---- law 26 (Phase 3279 / Phase 3359): a grid sorts text in the evaluator's order on both pipelines ----
    // Run with the process evaluator cleared to prove GridModel requires zero compute evaluator.
    let savedEvaluator = Fuaran.UI.Renderer.BindingResolver.currentComputeEvaluator ()

    Fuaran.UI.Renderer.BindingResolver.clearComputeEvaluator ()

    let gridTextOrder =
        try
            GridTextOrderLaw.gridTextOrderLaw ()
        finally
            match savedEvaluator with
            | Some ev -> Fuaran.UI.Renderer.BindingResolver.registerComputeEvaluator ev
            | None -> ()

    for line in gridTextOrder.Lines do
        printfn "%s" line

    // ---- law 27 (Phase 2780): the AI wire reads and writes one text identically on both pipelines ----
    let aiWire = AiWireLaw.aiWireLaw ()

    for line in aiWire.Lines do
        printfn "%s" line

    let violations =
        Laws.mergeViolations mergeVerdict
        + laneFailures
        + footprintInFailures
        + reconcileAsymmetric
        + List.length mergeAdequacy
        + Laws.deflateViolations deflateCases
        + Laws.selectionFieldViolations selectionCases
        + Laws.dateSentinelViolations dateCases
        + Laws.checkpointViolations checkpointCases
        + Laws.numberFormatViolations numberFormatCases
        + boardSnapshot.Violations
        + operability.Violations
        + sanitize.Violations
        + sanitizeKit.Violations
        + escape.Violations
        + floatLayout.Violations
        + dagBatchProbeViolations
        + fragments.Violations
        + pageLayers.Violations
        + bindingType.Violations
        + nativeDiff.Violations
        + programDetail.Violations
        + themeNumber.Violations
        + colourDesigner.Violations
        + stateText.Violations
        + drawing3DLabel.Violations
        + charts3D.Violations
        + fieldValue.Violations
        + gridTextOrder.Violations
        + aiWire.Violations

    // ---- law 10: a signed page verifies through the published provider ----
    // Phase 2570. Asynchronous, as WebCrypto is: the TOTAL line is printed once
    // this law has answered, on both pipelines, so it stays the last line.
    let finish (attestation: AttestationLaw.AttestationLaw) : int =
        for line in attestation.Lines do
            printfn "%s" line

        let total = violations + attestation.Violations
        printfn "TOTAL violations=%d" total

        let exitCode = if total = 0 then 0 else 1
        setExitCode exitCode
        exitCode

#if FABLE_COMPILER
    // Node cannot block on a promise: the law runs to completion on the event loop,
    // and `finish` sets the exit status when it does. A law that never answers
    // prints no TOTAL line, which the runner refuses.
    Async.StartImmediate(
        async {
            let! attestation = AttestationLaw.attestationLaw ()
            finish attestation |> ignore
        }
    )

    0
#else
    AttestationLaw.attestationLaw () |> Async.RunSynchronously |> finish
#endif
