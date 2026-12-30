namespace Fuaran.UI.Telemetry.Abstractions

open System

// ============================================================================
//  RecomputeTelemetry — recompute footprint + elapsed time per state write
//  or live-transform evaluation (Phase 1763).
//
//  Pairs two scales on every record:
//   1. Deterministic footprint (identical on every host): which sites were
//      dirty (primed or restricted), reused, or declined to full recompute
//      (with the decline-reason token), plus `RowsEvaluated`.
//   2. Host-supplied elapsed time (`ElapsedMs`) and timestamp (`Timestamp`),
//      read through `RecomputeClock` — the language tier reads no clock itself.
//
//  Additive opt-in sink contract (`IRecomputeTelemetrySink`):
//  `IFuaranTelemetrySink` stays pinned at its six members (checked by
//  `ProviderSubjectTests.fs`), so `NoOpSink` and every existing sink keep
//  compiling untouched. `InMemorySink` and `ConsoleSink` in
//  `Fuaran.UI.Telemetry.Default` implement `IRecomputeTelemetrySink`
//  alongside `IFuaranTelemetrySink`.
// ============================================================================

/// One site that declined incremental maintenance and fell back to a full
/// recompute, paired with its stable decline-reason token (e.g.
/// `Fuaran.Compute.Incremental.reasonString`).
type DeclinedSite =
    {
        /// The site identifier (matching `LiveTransformStore`'s site key).
        Site: string
        /// The stable decline-reason token describing why incremental
        /// maintenance was declined.
        Reason: string
    }

/// One recompute telemetry record emitted for a state write or live-transform
/// evaluation.
type RecomputeTelemetry =
    {
        /// Opaque identifier correlating this record with the state write or
        /// evaluation that triggered it.
        WriteId: string
        /// State keys written by the triggering write (empty when emitted for
        /// a standalone store evaluation without a write context).
        KeysWritten: string list
        /// Sites that were dirty and evaluated incrementally (primed or
        /// restricted to a delta — neither reused nor declined to full).
        SitesDirty: string list
        /// Sites whose prior result was reused with zero re-evaluation.
        SitesReused: string list
        /// Sites that declined incremental maintenance and ran a full
        /// recompute, each paired with its stable decline-reason token.
        SitesDeclined: DeclinedSite list
        /// Total row expressions evaluated across the sites in this record.
        RowsEvaluated: int
        /// Elapsed evaluation time in milliseconds, supplied by the host
        /// through `RecomputeClock` (`>= 0.0`).
        ElapsedMs: float
        /// Event timestamp in UTC, supplied by the host through
        /// `RecomputeClock`.
        Timestamp: DateTimeOffset
    }

/// Host-supplied clock seam for recompute telemetry. The language tier reads
/// no clock itself (`DateTime.UtcNow`, `Stopwatch`, `performance.now` never
/// appear in `Fuaran.UI.Telemetry.Abstractions` or `Fuaran.UI.ServerDriven`).
type RecomputeClock =
    {
        /// Monotonic milliseconds for elapsed-time deltas (`after - before`).
        NowMs: unit -> float
        /// UTC timestamp for `RecomputeTelemetry.Timestamp`.
        UtcNow: unit -> DateTimeOffset
    }

/// Opt-in companion sink interface for `RecomputeTelemetry` records.
/// Sync fire-and-forget; implementations must not throw.
type IRecomputeTelemetrySink =
    abstract member RecordRecompute: telemetry: RecomputeTelemetry -> unit

[<RequireQualifiedAccess>]
module RecomputeTelemetry =
    /// The explicit no-op recompute sink.
    let noop: IRecomputeTelemetrySink =
        { new IRecomputeTelemetrySink with
            member _.RecordRecompute _ = () }

    /// Best-effort dispatch — swallows any exception thrown by `sink` so
    /// telemetry never poisons the evaluation path.
    let record (sink: IRecomputeTelemetrySink) (telemetry: RecomputeTelemetry) : unit =
        try
            sink.RecordRecompute telemetry
        with _ ->
            ()
