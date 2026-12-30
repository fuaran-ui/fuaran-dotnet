namespace Fuaran.UI.Telemetry.Default

open System
open System.Diagnostics
open Fuaran.UI.Telemetry.Abstractions

// ============================================================================
//  RecomputeClock — default host-side clock implementation (Phase 1763).
//
//  Lives in `Fuaran.UI.Telemetry.Default` so the language tier
//  (`Fuaran.UI.Telemetry.Abstractions` and `Fuaran.UI.ServerDriven`) reads no
//  clock itself. Mirrors `Apply.fs`'s Fable-portable monotonic clock:
//  `performance.now()` under Fable, process `Stopwatch` on .NET.
// ============================================================================

[<RequireQualifiedAccess>]
module RecomputeClock =
#if FABLE_COMPILER
    open Fable.Core

    [<Emit("(typeof performance !== 'undefined' && performance.now) ? performance.now() : Date.now()")>]
    let private nowMs () : float = jsNative
#else
    let private clock = Stopwatch.StartNew()

    let private nowMs () : float = clock.Elapsed.TotalMilliseconds
#endif

    /// Default host clock: monotonic milliseconds + UTC wall timestamp.
    let system: RecomputeClock =
        { NowMs = nowMs
          UtcNow = fun () -> DateTimeOffset.UtcNow }
