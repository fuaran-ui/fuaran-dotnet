namespace Fuaran.UI.ServerDriven

open System

// ============================================================================
//  Shared budgets and limits for the live transports (Phase 787 / Phase 3361).
//
//  Phase 211 capped the SSE+POST body at 1 MB inside the POST handler while
//  WebSocket had no cap; Phase 787 moved that inbound budget here so both
//  transports read one value. Phase 3036 then added global, per-IP and idle
//  limits to WebSocket alone (`LiveWsDefaults`), leaving SSE+POST without any
//  of them and without a keepalive heartbeat.
//
//  Phase 3361 unifies every connection, lifecycle, heartbeat and outbound-queue
//  limit into one `LiveLimits` record here. Both transports take `Limits:
//  LiveLimits` on their config, enforce every member identically, refuse any
//  connection-limit breach with `429 Too Many Requests`, and send a heartbeat
//  (SSE comment frame or WebSocket ping) at `HeartbeatInterval`.
//
//  Every limit counts for ONE process instance; cluster-wide limits across
//  multiple instances belong at the load balancer.
//
//  The `LiveLimits` record and defaults are Fable-clean so the client tier's
//  transpile passes straight over them. The server-only `LiveConnectionLimiter`
//  sits under `#if !FABLE_COMPILER`, matching `Reconnect.fs`.
// ============================================================================

/// Shared per-instance connection, lifecycle, heartbeat and outbound-queue
/// limits enforced identically by both live transports (SSE+POST and WebSocket).
type LiveLimits =
    {
        /// Maximum concurrent active live connections across this instance.
        /// Default: 4096. Per-instance only; cross-instance caps belong at the
        /// load balancer.
        MaxConnections: int
        /// Maximum concurrent active live connections from one client address.
        /// Default: 64. Per-instance only.
        MaxConnectionsPerAddress: int
        /// Maximum concurrent active live connections for one authenticated
        /// principal. Default: 16. When the host's `ResolvePrincipal` returns
        /// `""` (no principal supplied), this member is NOT enforced.
        /// Per-instance only.
        MaxConnectionsPerPrincipal: int
        /// Maximum idle period without an inbound client event or outbound
        /// application frame before the server closes the stream or socket.
        /// Heartbeats do NOT reset this timer. Default: 2 minutes. Zero or
        /// negative disables server-side idle closing.
        IdleTimeout: TimeSpan
        /// Interval between server-to-client keepalive heartbeats (an SSE
        /// comment frame `: heartbeat\n\n` with no `id:` line, or a WebSocket
        /// RFC 6455 Ping). Default: 30 seconds — below common 60-second proxy
        /// idle timeouts and below the 2-minute `IdleTimeout`. Zero or negative
        /// disables heartbeats.
        HeartbeatInterval: TimeSpan
        /// Maximum buffered outbound frames per active connection queue before
        /// the stalled-reader guard closes the stream or socket so the client
        /// reconnect-replays. Default: 256.
        OutboundQueueCapacity: int
        /// Phase 3271 — capacity of each built-in remote session's inbound
        /// `Fuaran.MVU.Kernel.FixedRing` (`Remote.Capacity`). When full, an
        /// inbound event is refused (`LiveAdmission.Refused` — HTTP `429` on
        /// SSE+POST, close `1013` on WebSocket). Default: 64.
        InboundQueueCapacity: int
        /// Phase 3271 — number of outbound view frames retained in each
        /// built-in remote session's resync ring (`Remote.History`). A
        /// reconnect from behind the oldest retained view frame is answered
        /// with a full-document baseline frame. Default: 512.
        ReplayHistoryCapacity: int
    }

/// Shared defaults and constants for `LiveLimits`.
[<RequireQualifiedAccess; CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module LiveLimits =
    /// The default cap on ONE inbound live event, in bytes (1 MB).
    ///
    /// A live event is a small JSON envelope — a node id, an event name, a flat
    /// payload map — so a megabyte is already generous by three orders of
    /// magnitude. It is a denial-of-service floor, not a sizing knob: the point
    /// is that an unbounded read is refused, and a host whose events
    /// legitimately approach this has a design question rather than a
    /// configuration one.
    ///
    /// Each transport expresses exceeding it in its own vocabulary: SSE+POST
    /// answers `413 Payload Too Large`; WebSocket closes with `MessageTooBig`
    /// (1009). Same budget, same refusal, two protocols.
    let defaultMaxInboundBytes: int64 = 1L * 1024L * 1024L

    /// Default per-instance maximum concurrent live connections (4,096 — the
    /// WebSocket transport's prior default).
    [<Literal>]
    let defaultMaxConnections = 4096

    /// Default per-instance maximum concurrent live connections from one client
    /// address (64 — the WebSocket transport's prior default).
    [<Literal>]
    let defaultMaxConnectionsPerAddress = 64

    /// Default per-instance maximum concurrent live connections for one
    /// authenticated principal (16 — covers multi-tab and multi-device use for
    /// one user while bounding session amplification from one credential;
    /// unenforced when `ResolvePrincipal` returns `""`).
    [<Literal>]
    let defaultMaxConnectionsPerPrincipal = 16

    /// Default server-side idle timeout without application traffic (2 minutes
    /// — the WebSocket transport's prior default).
    let defaultIdleTimeout = TimeSpan.FromMinutes 2.0

    /// Default keepalive heartbeat interval (30 seconds — strictly below common
    /// 60-second proxy idle timeouts and below the 2-minute `IdleTimeout`).
    let defaultHeartbeatInterval = TimeSpan.FromSeconds 30.0

    /// Default per-connection outbound frame queue capacity (256 frames —
    /// matching `SseDefaults.FrameQueueCapacity` and
    /// `WsDefaults.FrameQueueCapacity`).
    [<Literal>]
    let defaultOutboundQueueCapacity = 256

    /// Phase 3271 — default capacity of each built-in remote session's inbound
    /// fixed-ring message queue (`Fuaran.MVU.Remote` `Remote.create` default:
    /// 64 envelopes).
    [<Literal>]
    let defaultInboundQueueCapacity = 64

    /// Phase 3271 — default number of view frames retained in each built-in
    /// remote session's resync ring (512 frames).
    [<Literal>]
    let defaultReplayHistoryCapacity = 512

    /// Stated multiple of `HeartbeatInterval` after which absence of heartbeats
    /// is treated as a lost connection (3× interval: 90 s at the 30 s default).
    /// Mirrored in `content/fuaran-live-patch.js` (`HEARTBEAT_MISS_MULTIPLIER`)
    /// and used as the WebSocket `KeepAliveTimeout` multiple.
    [<Literal>]
    let heartbeatMissMultiplier = 3

    /// The SSE comment heartbeat wire frame: no `id:` line (so `Last-Event-ID`
    /// is untouched) and no `event:`/`data:` line (so it carries no patches or
    /// effects).
    [<Literal>]
    let sseHeartbeatFrame = ": heartbeat\n\n"

    /// Default per-instance live connection limits shared by both transports.
    let defaults: LiveLimits =
        { MaxConnections = defaultMaxConnections
          MaxConnectionsPerAddress = defaultMaxConnectionsPerAddress
          MaxConnectionsPerPrincipal = defaultMaxConnectionsPerPrincipal
          IdleTimeout = defaultIdleTimeout
          HeartbeatInterval = defaultHeartbeatInterval
          OutboundQueueCapacity = defaultOutboundQueueCapacity
          InboundQueueCapacity = defaultInboundQueueCapacity
          ReplayHistoryCapacity = defaultReplayHistoryCapacity }

#if !FABLE_COMPILER

open System.Collections.Generic
open System.Threading

/// Per-instance active connection limiter shared by both live transports
/// (Phase 3361). Enforces `MaxConnections`, `MaxConnectionsPerAddress`, and —
/// whenever a non-empty principal is supplied — `MaxConnectionsPerPrincipal`.
/// Entries are removed when their count returns to zero so address or principal
/// churn never grows memory.
[<Sealed>]
type LiveConnectionLimiter(limits: LiveLimits) =
    let gate = obj ()
    let mutable activeGlobal = 0
    let perAddress = Dictionary<string, int>(StringComparer.Ordinal)
    let perPrincipal = Dictionary<string, int>(StringComparer.Ordinal)

    /// Compute the keepalive response timeout for a heartbeat interval
    /// (`heartbeatMissMultiplier * interval`), saturating safely at
    /// `TimeSpan.MaxValue` without `int64` overflow.
    static member KeepAliveTimeoutFor(interval: TimeSpan) : TimeSpan =
        let mult = int64 LiveLimits.heartbeatMissMultiplier
        let maxTicks = TimeSpan.MaxValue.Ticks / mult

        if interval.Ticks >= maxTicks then
            TimeSpan.MaxValue
        else
            TimeSpan.FromTicks(interval.Ticks * mult)

    /// Number of currently active connections tracked by this limiter.
    member _.ActiveConnections = lock gate (fun () -> activeGlobal)

    /// Attempt to acquire one connection slot for `(address, principal)`.
    /// Returns `Some release` on admission (call `release ()` once when the
    /// stream or socket ends; repeated calls are safe no-ops), or `None` when
    /// any configured cap is reached. When `principal` is `null` or `""`,
    /// `MaxConnectionsPerPrincipal` is not enforced.
    member _.TryAcquire(address: string, principal: string) : (unit -> unit) option =
        let hasPrincipal = not (String.IsNullOrEmpty principal)

        if
            limits.MaxConnections <= 0
            || limits.MaxConnectionsPerAddress <= 0
            || (hasPrincipal && limits.MaxConnectionsPerPrincipal <= 0)
        then
            None
        else
            let addrKey =
                if String.IsNullOrEmpty address then
                    "<in-process>"
                else
                    address

            lock gate (fun () ->
                let currentAddr =
                    match perAddress.TryGetValue addrKey with
                    | true, n -> n
                    | false, _ -> 0

                let currentPrincipal =
                    if hasPrincipal then
                        match perPrincipal.TryGetValue principal with
                        | true, n -> n
                        | false, _ -> 0
                    else
                        0

                if
                    activeGlobal >= limits.MaxConnections
                    || currentAddr >= limits.MaxConnectionsPerAddress
                    || (hasPrincipal && currentPrincipal >= limits.MaxConnectionsPerPrincipal)
                then
                    None
                else
                    activeGlobal <- activeGlobal + 1
                    perAddress[addrKey] <- currentAddr + 1

                    if hasPrincipal then
                        perPrincipal[principal] <- currentPrincipal + 1

                    let mutable released = 0

                    Some(fun () ->
                        if Interlocked.Exchange(&released, 1) = 0 then
                            lock gate (fun () ->
                                activeGlobal <- max 0 (activeGlobal - 1)

                                match perAddress.TryGetValue addrKey with
                                | true, n when n > 1 -> perAddress[addrKey] <- n - 1
                                | true, _ -> perAddress.Remove addrKey |> ignore
                                | false, _ -> ()

                                if hasPrincipal then
                                    match perPrincipal.TryGetValue principal with
                                    | true, n when n > 1 -> perPrincipal[principal] <- n - 1
                                    | true, _ -> perPrincipal.Remove principal |> ignore
                                    | false, _ -> ())))

#endif
