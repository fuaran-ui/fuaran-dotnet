module Fuaran.UI.Telemetry.Drift.RecomputeDrift

open Fuaran.UI.Telemetry.Abstractions

// ============================================================================
//  Recompute footprint + elapsed-time drift detector (Phase 1763).
//
//  Watches three window-over-window regressions over `RecomputeTelemetry`:
//   1. Reuse share falling (`ReuseShareFalling`): sites that used to reuse
//      prior results are now recomputing.
//   2. Full-recompute share rising (`FullRecomputeShareRising`): sites that
//      used to restrict to a delta are now declining to full recompute. Checked
//      both window-wide (`site = None`) and per site (`site = Some name`), so a
//      single site flipping on a multi-site board is still caught and named
//      together with its decline-reason tokens.
//   3. Time-per-expression rising with a flat footprint
//      (`TimePerExpressionRising`): `MeanRowsEvaluated` stayed within the flat
//      tolerance while `ElapsedMs / RowsEvaluated` climbed — the exact shape of
//      an evaluator slowdown that a footprint-only counter misses.
// ============================================================================

/// Operator-tunable thresholds for `RecomputeDrift.run`. Percentages are in
/// `0.0..1.0` scale (`0.10` = 10pp).
type RecomputeDriftThresholds =
    {
        /// Minimum drop in reuse share (`baseline - current`) to emit
        /// `ReuseShareFalling`. Default `0.10` (10pp).
        ReuseShareDropPct: float
        /// Minimum rise in full-recompute share (`current - baseline`) to emit
        /// `FullRecomputeShareRising` (window-wide and per-site). Default
        /// `0.10` (10pp).
        FullRecomputeShareRisePct: float
        /// Maximum relative change in mean `RowsEvaluated`
        /// (`abs(curr - base) / base`) for the footprint to count as flat.
        /// Default `0.15` (+/- 15%).
        FlatFootprintTolerancePct: float
        /// Minimum multiplicative increase in ms per evaluated row expression
        /// (`currentMsPerRow / baselineMsPerRow`) to emit
        /// `TimePerExpressionRising` when the footprint is flat. Default `1.5`.
        TimePerExpressionRiseFactor: float
        /// Minimum baseline record count before any rule fires. Default `20`.
        MinBaselineSamples: int
    }

/// Default thresholds for `RecomputeDrift.run`.
let defaultThresholds: RecomputeDriftThresholds =
    { ReuseShareDropPct = 0.10
      FullRecomputeShareRisePct = 0.10
      FlatFootprintTolerancePct = 0.15
      TimePerExpressionRiseFactor = 1.5
      MinBaselineSamples = 20 }

/// Aggregate summary of one `RecomputeTelemetry` window.
type RecomputeWindowSummary =
    { SampleCount: int
      DirtySiteEvaluations: int
      ReusedSiteEvaluations: int
      DeclinedSiteEvaluations: int
      TotalSiteEvaluations: int
      ReuseShare: float
      FullRecomputeShare: float
      TotalRowsEvaluated: int
      TotalElapsedMs: float
      MeanRowsEvaluated: float
      MsPerExpression: float option }

/// One window-over-window drift rule that fired.
type RecomputeDriftRule =
    | ReuseShareFalling of baselineShare: float * currentShare: float * dropPct: float
    | FullRecomputeShareRising of
        site: string option *
        baselineShare: float *
        currentShare: float *
        risePct: float *
        reasons: string list
    | TimePerExpressionRising of
        baselineMsPerRow: float *
        currentMsPerRow: float *
        factor: float *
        baselineMeanRows: float *
        currentMeanRows: float

/// Result of comparing a `current` window against a `baseline` window.
type RecomputeDriftResult =
    | InsufficientData of baselineSampleCount: int * currentSampleCount: int
    | NoRegression of baseline: RecomputeWindowSummary * current: RecomputeWindowSummary
    | DriftDetected of
        findings: RecomputeDriftRule list *
        baseline: RecomputeWindowSummary *
        current: RecomputeWindowSummary

type private SiteCounts =
    { Total: int
      Declined: int
      Reasons: Set<string> }

let private emptySiteCounts =
    { Total = 0
      Declined = 0
      Reasons = Set.empty }

let private perSiteCounts (records: RecomputeTelemetry array) : Map<string, SiteCounts> =
    let addTotal (m: Map<string, SiteCounts>) (site: string) =
        let c = Map.tryFind site m |> Option.defaultValue emptySiteCounts
        Map.add site { c with Total = c.Total + 1 } m

    let addDeclined (m: Map<string, SiteCounts>) (d: DeclinedSite) =
        let c = Map.tryFind d.Site m |> Option.defaultValue emptySiteCounts

        Map.add
            d.Site
            { Total = c.Total + 1
              Declined = c.Declined + 1
              Reasons = Set.add d.Reason c.Reasons }
            m

    let mutable acc = Map.empty

    for r in records do
        for s in r.SitesDirty do
            acc <- addTotal acc s

        for s in r.SitesReused do
            acc <- addTotal acc s

        for d in r.SitesDeclined do
            acc <- addDeclined acc d

    acc

/// Summarise a window of `RecomputeTelemetry` records.
let summarize (records: RecomputeTelemetry seq) : RecomputeWindowSummary =
    let arr = records |> Seq.toArray
    let mutable dirty = 0
    let mutable reused = 0
    let mutable declined = 0
    let mutable totalRows = 0
    let mutable totalElapsed = 0.0
    let mutable positiveRowCount = 0
    let mutable positiveRowSum = 0
    let mutable positiveRowElapsed = 0.0

    for r in arr do
        dirty <- dirty + List.length r.SitesDirty
        reused <- reused + List.length r.SitesReused
        declined <- declined + List.length r.SitesDeclined
        totalRows <- totalRows + r.RowsEvaluated
        totalElapsed <- totalElapsed + r.ElapsedMs

        if r.RowsEvaluated > 0 then
            positiveRowCount <- positiveRowCount + 1
            positiveRowSum <- positiveRowSum + r.RowsEvaluated
            positiveRowElapsed <- positiveRowElapsed + r.ElapsedMs

    let totalSites = dirty + reused + declined

    let reuseShare =
        if totalSites = 0 then
            0.0
        else
            float reused / float totalSites

    let fullShare =
        if totalSites = 0 then
            0.0
        else
            float declined / float totalSites

    let meanRows =
        if positiveRowCount = 0 then
            0.0
        else
            float positiveRowSum / float positiveRowCount

    let msPerExpr =
        if positiveRowSum > 0 then
            Some(positiveRowElapsed / float positiveRowSum)
        else
            None

    { SampleCount = arr.Length
      DirtySiteEvaluations = dirty
      ReusedSiteEvaluations = reused
      DeclinedSiteEvaluations = declined
      TotalSiteEvaluations = totalSites
      ReuseShare = reuseShare
      FullRecomputeShare = fullShare
      TotalRowsEvaluated = totalRows
      TotalElapsedMs = totalElapsed
      MeanRowsEvaluated = meanRows
      MsPerExpression = msPerExpr }

/// Compare `current` against `baseline` under `thresholds`.
let run
    (thresholds: RecomputeDriftThresholds)
    (baseline: RecomputeTelemetry seq)
    (current: RecomputeTelemetry seq)
    : RecomputeDriftResult =
    let baseArr = baseline |> Seq.toArray
    let currArr = current |> Seq.toArray
    let baseSummary = summarize baseArr
    let currSummary = summarize currArr

    if
        baseSummary.SampleCount < thresholds.MinBaselineSamples
        || currSummary.SampleCount = 0
    then
        InsufficientData(baseSummary.SampleCount, currSummary.SampleCount)
    else
        let findings = ResizeArray<RecomputeDriftRule>()

        // Rule 1: reuse share falling.
        if baseSummary.TotalSiteEvaluations > 0 && currSummary.TotalSiteEvaluations > 0 then
            let drop = baseSummary.ReuseShare - currSummary.ReuseShare

            if drop >= thresholds.ReuseShareDropPct then
                findings.Add(ReuseShareFalling(baseSummary.ReuseShare, currSummary.ReuseShare, drop))

        // Rule 2: full-recompute share rising (aggregate + per-site).
        if baseSummary.TotalSiteEvaluations > 0 && currSummary.TotalSiteEvaluations > 0 then
            let rise = currSummary.FullRecomputeShare - baseSummary.FullRecomputeShare

            if rise >= thresholds.FullRecomputeShareRisePct then
                let reasons =
                    currArr
                    |> Seq.collect (fun r -> r.SitesDeclined |> Seq.map _.Reason)
                    |> Set.ofSeq
                    |> Set.toList

                findings.Add(
                    FullRecomputeShareRising(
                        None,
                        baseSummary.FullRecomputeShare,
                        currSummary.FullRecomputeShare,
                        rise,
                        reasons
                    )
                )

        let baseSites = perSiteCounts baseArr
        let currSites = perSiteCounts currArr

        for KeyValue(site, currCount) in currSites do
            match Map.tryFind site baseSites with
            | Some baseCount when baseCount.Total > 0 && currCount.Total > 0 ->
                let baseShare = float baseCount.Declined / float baseCount.Total
                let currShare = float currCount.Declined / float currCount.Total
                let rise = currShare - baseShare

                if rise >= thresholds.FullRecomputeShareRisePct then
                    findings.Add(
                        FullRecomputeShareRising(Some site, baseShare, currShare, rise, Set.toList currCount.Reasons)
                    )
            | _ -> ()

        // Rule 3: time-per-expression rising with a flat footprint.
        match baseSummary.MsPerExpression, currSummary.MsPerExpression with
        | Some baseMs, Some currMs when baseMs > 0.0 && baseSummary.MeanRowsEvaluated > 0.0 ->
            let footprintChange =
                abs (currSummary.MeanRowsEvaluated - baseSummary.MeanRowsEvaluated)
                / baseSummary.MeanRowsEvaluated

            let factor = currMs / baseMs

            if
                footprintChange <= thresholds.FlatFootprintTolerancePct
                && factor >= thresholds.TimePerExpressionRiseFactor
            then
                findings.Add(
                    TimePerExpressionRising(
                        baseMs,
                        currMs,
                        factor,
                        baseSummary.MeanRowsEvaluated,
                        currSummary.MeanRowsEvaluated
                    )
                )
        | _ -> ()

        if findings.Count = 0 then
            NoRegression(baseSummary, currSummary)
        else
            DriftDetected(List.ofSeq findings, baseSummary, currSummary)

/// Format one `RecomputeDriftRule` as a human-readable diagnostic line.
let formatRule (rule: RecomputeDriftRule) : string =
    match rule with
    | ReuseShareFalling(b, c, drop) ->
        sprintf
            "  reuse-share        REGRESSION  baseline=%.1f%% current=%.1f%% drop=%.1fpp"
            (b * 100.0)
            (c * 100.0)
            (drop * 100.0)
    | FullRecomputeShareRising(None, b, c, rise, reasons) ->
        sprintf
            "  full-recompute     REGRESSION  baseline=%.1f%% current=%.1f%% rise=%.1fpp reasons=%s"
            (b * 100.0)
            (c * 100.0)
            (rise * 100.0)
            (String.concat "," reasons)
    | FullRecomputeShareRising(Some site, b, c, rise, reasons) ->
        sprintf
            "  site:%-13s REGRESSION  baseline=%.1f%% current=%.1f%% rise=%.1fpp reasons=%s"
            site
            (b * 100.0)
            (c * 100.0)
            (rise * 100.0)
            (String.concat "," reasons)
    | TimePerExpressionRising(bMs, cMs, factor, bRows, cRows) ->
        sprintf
            "  ms-per-expr        REGRESSION  baseline=%.4fms/row current=%.4fms/row factor=%.2fx meanRows=%.1f->%.1f"
            bMs
            cMs
            factor
            bRows
            cRows
