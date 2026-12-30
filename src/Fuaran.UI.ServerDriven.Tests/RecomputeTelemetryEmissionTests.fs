module Fuaran.UI.ServerDriven.Tests.RecomputeTelemetryEmissionTests

open System
open Expecto
open Fuaran.Core
open Fuaran.Compute
open Fuaran.UI.ServerDriven
open Fuaran.UI.Telemetry.Abstractions
open Fuaran.UI.Telemetry.Default
open Fuaran.UI.Telemetry.Drift

let private fixedTime = DateTimeOffset(2026, 9, 18, 12, 0, 0, TimeSpan.Zero)

/// Deterministic host-supplied clock: every pair of `NowMs()` calls (start,
/// end) advances by `stepMs`, so every evaluation records `ElapsedMs = stepMs`
/// with zero wall-clock dependency.
let private scriptedClock (stepMs: float) : RecomputeClock =
    let mutable ticks = 0

    { NowMs =
        fun () ->
            let current = float ticks * stepMs
            ticks <- ticks + 1
            current
      UtcNow = fun () -> fixedTime }

let private makeOrders (n: int) (overrideRow0Value: float) : Table =
    { Schema = [ Field.create "id" IntType; Field.create "value" FloatType ]
      Columns =
        [ Column.ofInts "id" (Vector.init n id) AllValid
          Column.ofFloats
              "value"
              (Vector.init n (fun i -> if i = 0 then overrideRow0Value else float (i * 10)))
              AllValid ] }

let private restrictedPipeline: Transform list =
    [ Filter(Binary(Gt, Col "value", Lit(Float 15.0))) ]

[<Tests>]
let recomputeTelemetryEmissionTests =
    testList
        "LiveTransformStore RecomputeTelemetry emission (Phase 1763)"
        [ testCase "emits prime, reuse, restricted refresh, and declined full recompute using host-supplied clock"
          <| fun () ->
              let sink = InMemorySink()

              let telemetry: LiveTransformTelemetry =
                  { Sink = sink :> IRecomputeTelemetrySink
                    Clock = scriptedClock 2.5 }

              let store = LiveTransformStore(16, "id", Some telemetry)
              let t0 = makeOrders 20 5.0
              let t1 = makeOrders 20 50.0

              // 1. Prime
              let r0 =
                  store.EvaluateWithContext(Some "w-prime", [ "orders" ], "orders-site", "id", restrictedPipeline, t0)

              Expect.isOk r0 "prime succeeds"

              // 2. Same-source reuse
              let r1 =
                  store.EvaluateWithContext(Some "w-reuse", [ "other" ], "orders-site", "id", restrictedPipeline, t0)

              Expect.isOk r1 "reuse succeeds"

              // 3. Restricted refresh (1 row changed)
              let r2 =
                  store.EvaluateWithContext(Some "w-edit", [ "orders" ], "orders-site", "id", restrictedPipeline, t1)

              Expect.isOk r2 "restricted refresh succeeds"

              // 4. Declined full recompute (no row identity declared -> FullRefresh)
              let t2 = makeOrders 20 75.0

              let r3 =
                  store.EvaluateWithContext(Some "w-full", [ "orders" ], "orders-site", "", restrictedPipeline, t2)

              Expect.isOk r3 "full refresh succeeds"

              let records = sink.RecomputeRecords
              Expect.equal records.Length 4 "four telemetry records emitted"

              // Prime record
              Expect.equal records[0].WriteId "w-prime" "prime writeId"
              Expect.equal records[0].KeysWritten [ "orders" ] "prime keys"
              Expect.equal records[0].SitesDirty [ "orders-site" ] "prime marks site dirty"
              Expect.isEmpty records[0].SitesReused "prime has no reused sites"
              Expect.isEmpty records[0].SitesDeclined "prime has no declined sites"
              Expect.equal records[0].RowsEvaluated 20 "prime evaluates all 20 rows"
              Expect.floatClose Accuracy.medium records[0].ElapsedMs 2.5 "host-supplied elapsed ms"
              Expect.equal records[0].Timestamp fixedTime "host-supplied timestamp"

              // Reuse record
              Expect.equal records[1].WriteId "w-reuse" "reuse writeId"
              Expect.isEmpty records[1].SitesDirty "reuse has no dirty sites"
              Expect.equal records[1].SitesReused [ "orders-site" ] "reuse marks site reused"
              Expect.isEmpty records[1].SitesDeclined "reuse has no declined sites"
              Expect.equal records[1].RowsEvaluated 0 "reuse evaluates 0 rows"

              // Restricted refresh record
              Expect.equal records[2].WriteId "w-edit" "edit writeId"
              Expect.equal records[2].SitesDirty [ "orders-site" ] "restricted refresh marks site dirty"
              Expect.isEmpty records[2].SitesDeclined "restricted refresh is not declined"
              Expect.isLessThan records[2].RowsEvaluated 20 "restricted refresh evaluates fewer rows than full table"

              // Declined full recompute record
              Expect.equal records[3].WriteId "w-full" "full writeId"
              Expect.isEmpty records[3].SitesDirty "declined refresh is not in SitesDirty"
              Expect.isEmpty records[3].SitesReused "declined refresh is not in SitesReused"
              Expect.equal records[3].SitesDeclined.Length 1 "one declined site"
              Expect.equal records[3].SitesDeclined[0].Site "orders-site" "declined site named"
              Expect.isNonEmpty records[3].SitesDeclined[0].Reason "decline reason token present"
              Expect.equal records[3].RowsEvaluated 20 "full recompute evaluates all 20 rows"

          testCase "session flipping one site from restricted to full recompute trips RecomputeDrift naming that site"
          <| fun () ->
              let sink = InMemorySink()

              let telemetry: LiveTransformTelemetry =
                  { Sink = sink :> IRecomputeTelemetrySink
                    Clock = scriptedClock 1.0 }

              let store = LiveTransformStore(16, "id", Some telemetry)
              let summaryTable = makeOrders 10 5.0
              let baseOrders = makeOrders 25 5.0

              // Prime both sites before collecting the baseline window.
              Expect.isOk (store.Evaluate("league-orders", "id", restrictedPipeline, baseOrders)) "prime league-orders"

              Expect.isOk
                  (store.Evaluate("static-summary", "id", restrictedPipeline, summaryTable))
                  "prime static-summary"

              sink.Clear()

              // Baseline window: 10 writes where league-orders restricts cleanly and static-summary reuses.
              for i in 1..10 do
                  let edited = makeOrders 25 (float (100 + i))
                  Expect.isOk (store.Evaluate("league-orders", "id", restrictedPipeline, edited)) "baseline restricted"

                  Expect.isOk
                      (store.Evaluate("static-summary", "id", restrictedPipeline, summaryTable))
                      "baseline reuse"

              let baselineWindow = sink.RecomputeRecords
              sink.Clear()

              // Current window: static-summary still reuses, but league-orders flips to full recompute
              // (evaluated without row identity -> ReferencePath -> FullRecompute).
              for i in 11..20 do
                  let edited = makeOrders 25 (float (100 + i))
                  Expect.isOk (store.Evaluate("league-orders", "", restrictedPipeline, edited)) "current full recompute"
                  Expect.isOk (store.Evaluate("static-summary", "id", restrictedPipeline, summaryTable)) "current reuse"

              let currentWindow = sink.RecomputeRecords

              let thresholds =
                  { RecomputeDrift.defaultThresholds with
                      MinBaselineSamples = 10 }

              match RecomputeDrift.run thresholds baselineWindow currentWindow with
              | RecomputeDrift.DriftDetected(findings, _, _) ->
                  let namesLeagueOrders =
                      findings
                      |> List.exists (function
                          | RecomputeDrift.FullRecomputeShareRising(Some "league-orders", b, c, rise, reasons) ->
                              abs b < 1e-6
                              && abs (c - 1.0) < 1e-6
                              && rise >= 0.99
                              && not (List.isEmpty reasons)
                          | _ -> false)

                  Expect.isTrue
                      namesLeagueOrders
                      (sprintf "expected FullRecomputeShareRising naming league-orders in %A" findings)
              | other -> failtestf "expected DriftDetected, got %A" other ]
