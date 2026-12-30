module Fuaran.UI.Telemetry.Tests.RecomputeTelemetryTests

open System
open System.IO
open Expecto
open Fuaran.UI.Telemetry.Abstractions
open Fuaran.UI.Telemetry.Default
open Fuaran.UI.Telemetry.Drift

let private fixedTime = DateTimeOffset(2026, 9, 18, 12, 0, 0, TimeSpan.Zero)

let private mkRecord
    (writeId: string)
    (keys: string list)
    (dirty: string list)
    (reused: string list)
    (declined: DeclinedSite list)
    (rows: int)
    (elapsedMs: float)
    : RecomputeTelemetry =
    { WriteId = writeId
      KeysWritten = keys
      SitesDirty = dirty
      SitesReused = reused
      SitesDeclined = declined
      RowsEvaluated = rows
      ElapsedMs = elapsedMs
      Timestamp = fixedTime }

let private captureConsole (action: unit -> unit) : string =
    let original = Console.Out
    use sw = new StringWriter()
    Console.SetOut(sw)

    try
        action ()
    finally
        Console.SetOut(original)

    sw.ToString()

[<Tests>]
let recomputeTelemetryTests =
    testSequenced
    <| testList
        "RecomputeTelemetry (Phase 1763)"
        [ testCase "InMemorySink records, bounds, and clears RecomputeTelemetry"
          <| fun () ->
              let sink = InMemorySink(capacity = 2)
              let rs = sink :> IRecomputeTelemetrySink

              let r1 = mkRecord "w1" [ "orders" ] [ "s1" ] [] [] 5 0.5
              let r2 = mkRecord "w2" [ "orders" ] [] [ "s1" ] [] 0 0.01

              let r3 =
                  mkRecord
                      "w3"
                      [ "orders" ]
                      []
                      []
                      [ { Site = "s1"
                          Reason = "delta-is-full-refresh" } ]
                      1000
                      12.5

              rs.RecordRecompute r1
              rs.RecordRecompute r2
              Expect.equal sink.RecomputeRecords [ r1; r2 ] "records in insertion order"

              rs.RecordRecompute r3
              Expect.equal sink.RecomputeRecords [ r2; r3 ] "ring-buffer drops oldest at capacity"

              sink.Clear()
              Expect.isEmpty sink.RecomputeRecords "Clear empties recompute buffer"

          testCase "ConsoleSink formats RecomputeTelemetry with decline-reason tokens"
          <| fun () ->
              let sink = ConsoleSink() :> IRecomputeTelemetrySink

              let r =
                  mkRecord
                      "w-42"
                      [ "orders"; "targets" ]
                      [ "s-dirty" ]
                      [ "s-reused" ]
                      [ { Site = "s-full"
                          Reason = "step-not-row-local" } ]
                      250
                      3.25

              let output = captureConsole (fun () -> sink.RecordRecompute r)

              Expect.stringContains output "[fuaran.telemetry] recompute" "prefix"
              Expect.stringContains output "write=w-42" "write id"
              Expect.stringContains output "keys=orders,targets" "keys written"
              Expect.stringContains output "dirty=1 reused=1 declined=1" "site counts"
              Expect.stringContains output "rows=250" "rows evaluated"
              Expect.stringContains output "ms=3.250" "elapsed ms"
              Expect.stringContains output "declinedSites=s-full:step-not-row-local" "declined site and reason"

          testCase "NoOpSink stays unchanged and does not implement IRecomputeTelemetrySink"
          <| fun () ->
              let noOp = NoOpSink() :> obj
              Expect.isTrue (noOp :? IFuaranTelemetrySink) "NoOpSink still implements IFuaranTelemetrySink"
              Expect.isFalse (noOp :? IRecomputeTelemetrySink) "NoOpSink is untouched by Phase 1763"

          testCase "RecomputeTelemetry.record swallows throwing sinks"
          <| fun () ->
              let throwing =
                  { new IRecomputeTelemetrySink with
                      member _.RecordRecompute _ = failwith "boom" }

              let r = mkRecord "w-err" [] [ "s1" ] [] [] 1 0.1
              RecomputeTelemetry.record throwing r

          testCase "RecomputeDrift returns InsufficientData when baseline is below MinBaselineSamples"
          <| fun () ->
              let thresholds =
                  { RecomputeDrift.defaultThresholds with
                      MinBaselineSamples = 5 }

              let baseline =
                  [ for i in 1..4 -> mkRecord (sprintf "b%d" i) [] [ "s1" ] [] [] 10 1.0 ]

              let current =
                  [ for i in 1..5 -> mkRecord (sprintf "c%d" i) [] [ "s1" ] [] [] 10 1.0 ]

              match RecomputeDrift.run thresholds baseline current with
              | RecomputeDrift.InsufficientData(4, 5) -> ()
              | other -> failtestf "expected InsufficientData(4, 5), got %A" other

          testCase "RecomputeDrift returns NoRegression on a stable synthetic window"
          <| fun () ->
              let thresholds =
                  { RecomputeDrift.defaultThresholds with
                      MinBaselineSamples = 10 }

              let baseline =
                  [ for i in 1..10 -> mkRecord (sprintf "b%d" i) [ "k" ] [ "s1" ] [ "s2" ] [] 10 1.0 ]

              let current =
                  [ for i in 1..10 -> mkRecord (sprintf "c%d" i) [ "k" ] [ "s1" ] [ "s2" ] [] 10 1.05 ]

              match RecomputeDrift.run thresholds baseline current with
              | RecomputeDrift.NoRegression _ -> ()
              | other -> failtestf "expected NoRegression, got %A" other

          testCase "RecomputeDrift go-red: reuse share falling"
          <| fun () ->
              let thresholds =
                  { RecomputeDrift.defaultThresholds with
                      MinBaselineSamples = 10 }

              // Baseline: 4 reused, 1 dirty per write -> 80% reuse share.
              let baseline =
                  [ for i in 1..10 -> mkRecord (sprintf "b%d" i) [ "k" ] [ "s1" ] [ "s2"; "s3"; "s4"; "s5" ] [] 5 0.5 ]

              // Current: 1 reused, 4 dirty per write -> 20% reuse share (60pp drop).
              let current =
                  [ for i in 1..10 -> mkRecord (sprintf "c%d" i) [ "k" ] [ "s1"; "s2"; "s3"; "s4" ] [ "s5" ] [] 20 2.0 ]

              match RecomputeDrift.run thresholds baseline current with
              | RecomputeDrift.DriftDetected(findings, _, _) ->
                  let hasReuseDrop =
                      findings
                      |> List.exists (function
                          | RecomputeDrift.ReuseShareFalling(b, c, drop) ->
                              abs (b - 0.8) < 1e-6 && abs (c - 0.2) < 1e-6 && drop >= 0.59
                          | _ -> false)

                  Expect.isTrue hasReuseDrop (sprintf "expected ReuseShareFalling in %A" findings)
              | other -> failtestf "expected DriftDetected, got %A" other

          testCase "RecomputeDrift go-red: full-recompute share rising names the flipped site even on a 20-site board"
          <| fun () ->
              let thresholds =
                  { RecomputeDrift.defaultThresholds with
                      MinBaselineSamples = 10 }

              let otherSites =
                  [ for s in 1..20 do
                        if s <> 7 then
                            yield sprintf "site-%02d" s ]

              // Baseline: all 20 sites restricted (0% declined).
              let baseline =
                  [ for i in 1..10 -> mkRecord (sprintf "b%d" i) [ "orders" ] ("site-07" :: otherSites) [] [] 20 2.0 ]

              // Current: 19 sites stay restricted, only site-07 flips to full recompute
              // (global declined share is only 5% < 10%, but site-07 rose from 0% to 100%).
              let current =
                  [ for i in 1..10 ->
                        mkRecord
                            (sprintf "c%d" i)
                            [ "orders" ]
                            otherSites
                            []
                            [ { Site = "site-07"
                                Reason = "step-not-row-local" } ]
                            1019
                            50.0 ]

              match RecomputeDrift.run thresholds baseline current with
              | RecomputeDrift.DriftDetected(findings, _, _) ->
                  let namedSite07 =
                      findings
                      |> List.exists (function
                          | RecomputeDrift.FullRecomputeShareRising(Some "site-07", b, c, rise, reasons) ->
                              abs b < 1e-6
                              && abs (c - 1.0) < 1e-6
                              && rise >= 0.99
                              && List.contains "step-not-row-local" reasons
                          | _ -> false)

                  Expect.isTrue
                      namedSite07
                      (sprintf "expected per-site FullRecomputeShareRising for site-07 in %A" findings)
              | other -> failtestf "expected DriftDetected, got %A" other

          testCase "RecomputeDrift go-red: time-per-expression rising with a flat footprint"
          <| fun () ->
              let thresholds =
                  { RecomputeDrift.defaultThresholds with
                      MinBaselineSamples = 10 }

              // Baseline: 10 rows evaluated in 1.0 ms (0.10 ms/row).
              let baseline =
                  [ for i in 1..10 -> mkRecord (sprintf "b%d" i) [ "orders" ] [ "s1" ] [] [] 10 1.0 ]

              // Current: same flat footprint (10 rows), elapsed climbs to 5.0 ms (0.50 ms/row = 5x).
              let current =
                  [ for i in 1..10 -> mkRecord (sprintf "c%d" i) [ "orders" ] [ "s1" ] [] [] 10 5.0 ]

              match RecomputeDrift.run thresholds baseline current with
              | RecomputeDrift.DriftDetected(findings, _, _) ->
                  let hasRatioRule =
                      findings
                      |> List.exists (function
                          | RecomputeDrift.TimePerExpressionRising(bMs, cMs, factor, bRows, cRows) ->
                              abs (bMs - 0.1) < 1e-6
                              && abs (cMs - 0.5) < 1e-6
                              && factor >= 4.99
                              && abs (bRows - 10.0) < 1e-6
                              && abs (cRows - 10.0) < 1e-6
                          | _ -> false)

                  Expect.isTrue hasRatioRule (sprintf "expected TimePerExpressionRising in %A" findings)
              | other -> failtestf "expected DriftDetected, got %A" other

          testCase "RecomputeDrift falsifier: proportional footprint + elapsed growth does NOT trip ratio rule"
          <| fun () ->
              let thresholds =
                  { RecomputeDrift.defaultThresholds with
                      MinBaselineSamples = 10 }

              // Baseline: 10 rows in 1.0 ms (0.10 ms/row).
              let baseline =
                  [ for i in 1..10 -> mkRecord (sprintf "b%d" i) [ "orders" ] [ "s1" ] [] [] 10 1.0 ]

              // Current: 100 rows in 10.0 ms (still 0.10 ms/row; footprint not flat).
              let current =
                  [ for i in 1..10 -> mkRecord (sprintf "c%d" i) [ "orders" ] [ "s1" ] [] [] 100 10.0 ]

              match RecomputeDrift.run thresholds baseline current with
              | RecomputeDrift.NoRegression _ -> ()
              | other -> failtestf "expected NoRegression when ms/row is constant, got %A" other ]
