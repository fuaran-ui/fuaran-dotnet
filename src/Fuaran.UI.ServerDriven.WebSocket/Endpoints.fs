module Fuaran.UI.ServerDriven.WebSocket.Endpoints

open System
open System.Buffers
open System.Net.WebSockets
open System.Text
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Routing
open Microsoft.AspNetCore.Builder
open Microsoft.Extensions.Logging
open Microsoft.Extensions.Primitives
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.OriginCheck
open Fuaran.UI.ServerDriven.Driver
open Fuaran.UI.ServerDriven.Validation

// ============================================================================
//  WebSocket endpoint wiring (Phase 152, Track D — Backend 2).
//
//  One bidirectional channel: accept the WS, then run two loops on the one
//  socket:
//    - send pump   — drain the socket's frame queue → `ws.SendAsync` (a JSON
//                    text message per frame, `FrameWire.encodeJson`).
//    - receive loop — `ws.ReceiveAsync` → `Inbound.tryParseLiveEvent` →
//                    `Handle` (→ G1 → driver → frames back via the pump).
//  When either loop ends (client close / abort, or the queue closed), the
//  other is ended too and both are awaited.
//
//  ── Reconnect (Phase 2819) ──────────────────────────────────────────────────
//  A connection outlives the socket that opened it, exactly as an SSE
//  connection outlives its stream (Phase 1928), in the same registry type
//  (`LiveConnectionRegistry`, in the core). When a socket ends, its connection
//  is DETACHED and held for `ReconnectGrace`, then evicted. An upgrade naming
//  its last-applied `Frame.Seq` (`?lastSeq=`) whose cookie re-verifies and
//  names a registered connection RE-ATTACHES to it — the session the client
//  had — and is replayed what it missed, or re-baselined when the replay buffer
//  no longer holds all of it. An optional tab id (`?tab=`) scopes the
//  connection to one tab. The resume point travels on the query, not in a first
//  message, because whether to open a session at all is decided BEFORE the
//  socket is accepted (Phase 2170), and a browser `WebSocket` can set no
//  header. The host must enable WebSockets (`app.UseWebSockets()`); the
//  client's WS adapter owns its own backoff.
// ============================================================================

/// The default principal resolver: the authenticated user's name, or `""` when
/// the request is unauthenticated (no auth layered, or auth fail-open). Null-safe
/// against a missing `Identity`. Deliberately identical to the SSE backend's
/// resolver — the transport-parity test pins the two together.
let defaultResolvePrincipal (ctx: HttpContext) : string =
    match ctx.User.Identity with
    | null -> ""
    | identity when not identity.IsAuthenticated -> ""
    | identity -> identity.Name |> Option.ofObj |> Option.defaultValue ""

/// Per-app WS live config.
///
/// `MakeSession` builds a fresh `LiveSession` per connection.
///
/// `TokenPath` (Phase 787) is the mint endpoint. The WS upgrade is a single
/// request that both opens and authorises the session, so there is no second
/// request to gate the way the SSE backend gates its POST — the token must
/// therefore be issued BEFORE the upgrade. A `GET TokenPath` resolves the
/// principal, mints a bound `connId`, sets the correlation cookie and answers
/// 204; the client then opens the socket, which carries the cookie. That gives
/// the two transports the same two-endpoint shape: one endpoint mints the
/// principal-bound token, the other refuses anything that does not carry it.
///
/// `CookieName` is where that token rides. It defaults to `fuaran-conn-ws`,
/// distinct from the SSE backend's `fuaran-conn`, so a host running both
/// transports does not have one clobber the other's connId.
///
/// `Secret` (Phase 787) is the HMAC key the connId token is signed with, and
/// `ResolvePrincipal` resolves the identity it is bound to — both exactly as
/// `LiveAppConfig` carries them, and both gating through the same
/// `Fuaran.UI.ServerDriven.ConnToken`. `Secret` defaults to a fresh per-process
/// key: secure by default, but not restart-stable / multi-node; a host that
/// needs those supplies its own. **The host must layer auth in front of the WS
/// paths** — the resolver reflects whatever principal that auth established.
///
/// `MaxMessageBytes` (Phase 787) bounds the fragment accumulator. A single
/// inbound live event is a small JSON envelope; a client streaming endless
/// fragments would otherwise grow server memory without limit, because the
/// accumulator only flushes at `EndOfMessage`. Defaults to the SSE path's 1 MB
/// body cap (`LiveLimits.defaultMaxInboundBytes`, the one place the two
/// transports' budgets are written down). Exceeding it closes the socket with
/// `MessageTooBig` (1009).
///
/// `Limits` (Phase 3361) configures the shared per-instance connection caps
/// (`MaxConnections`, `MaxConnectionsPerAddress`, `MaxConnectionsPerPrincipal`),
/// server-side `IdleTimeout`, keepalive `HeartbeatInterval` (RFC 6455 Ping with
/// `KeepAliveTimeout` at `LiveLimits.heartbeatMissMultiplier * HeartbeatInterval`),
/// and `OutboundQueueCapacity`, matching `LiveAppConfig.Limits` identically.
/// Any connection-limit refusal answers `429 Too Many Requests` pre-accept.
type LiveWsConfig<'Model, 'Msg> =
    {
        Path: string
        TokenPath: string
        CookieName: string
        Secret: byte[]
        ResolvePrincipal: HttpContext -> string
        MaxMessageBytes: int64
        /// Phase 3036 / 3356 — explicit `Origin` allowlist (`scheme://host[:port]`).
        /// When empty (default), only the request's own origin is allowed (closing
        /// sibling-subdomain CSWSH where `SameSite=Strict` cookies still travel
        /// across subdomains). When non-empty, the request must prove one of the
        /// configured entries.
        AllowedOrigins: string list
        /// Phase 3356 — whether callers that are not browsers (sending neither
        /// `Origin` nor `Sec-Fetch-Site`) are permitted. Default `false` (fail
        /// closed: an upgrade or token request proving no origin is refused 403).
        AllowNonBrowserCallers: bool
        /// Phase 3356 — host hook called on every origin refusal (logged by
        /// default via `ILoggerFactory` or stderr as well).
        OnOriginRejected: OriginRefusal -> unit
        /// Phase 3361 — shared per-instance connection, idle, heartbeat and
        /// outbound-queue limits (defaults to `LiveLimits.defaults`).
        Limits: LiveLimits
        /// Phase 3271 — the `Fuaran.MVU.Remote.Channel` each built-in remote
        /// session opens on (`RemoteSession.defaultChannel` by default). Setting
        /// a channel whose `Anonymous` is `None` refuses unauthenticated
        /// connections (`ResolvePrincipal` returning `""`) with HTTP `401`
        /// pre-accept via `Session.Open` → `Refusal.Anonymous`.
        Channel: Fuaran.MVU.Remote.Channel
        MakeSession: unit -> LiveSession<'Model, 'Msg>
        /// Phase 3271 — per-connection opt-in hook receiving the resolved
        /// principal and the freshly opened `RemoteSession` before it starts
        /// serving inbound events (defaults to a no-op, matching
        /// `LiveAppConfig.ConfigureConnection`).
        ConfigureConnection: string -> RemoteSession<'Model, 'Msg> -> unit
    }

/// Default WS path (`/live/ws`) + token mint path (`/live/ws-token`) + cookie
/// (`fuaran-conn-ws`) + a fresh per-process HMAC secret + the default principal
/// resolver + the SSE path's 1 MB message cap + shared same-origin enforcement +
/// shared `LiveLimits.defaults`.
let defaultWsConfig (makeSession: unit -> LiveSession<'Model, 'Msg>) : LiveWsConfig<'Model, 'Msg> =
    { Path = "/live/ws"
      TokenPath = "/live/ws-token"
      CookieName = "fuaran-conn-ws"
      Secret = ConnToken.freshSecret ()
      ResolvePrincipal = defaultResolvePrincipal
      MaxMessageBytes = LiveLimits.defaultMaxInboundBytes
      AllowedOrigins = OriginPolicy.defaultPolicy.AllowedOrigins
      AllowNonBrowserCallers = OriginPolicy.defaultPolicy.AllowNonBrowserCallers
      OnOriginRejected = ignore
      Limits = LiveLimits.defaults
      Channel = RemoteSession.defaultChannel
      MakeSession = makeSession
      ConfigureConnection = fun _ _ -> () }

/// Phase 2170 — `defaultWsConfig` for a host that maps with
/// `mapFuaranLiveWebSocketAsync`. Every default is `defaultWsConfig`'s;
/// `MakeSession` is never called on that path (the async map takes its own
/// factory), and refuses loudly if a synchronous map is handed this config.
let defaultWsAsyncConfig<'Model, 'Msg> () : LiveWsConfig<'Model, 'Msg> =
    defaultWsConfig (fun () ->
        invalidOp
            "this LiveWsConfig was built by defaultWsAsyncConfig: map it with mapFuaranLiveWebSocketAsync, which awaits its own session factory")

/// Phase 2819 — the query parameter a reconnecting socket names its
/// last-applied `Frame.Seq` with (the WebSocket form of SSE's `Last-Event-ID`).
[<Literal>]
let LastSeqQueryParameter = "lastSeq"

/// Phase 2819 — the query parameter naming the tab a socket (and the token
/// request before it) belongs to; the same name the SSE backend reads.
[<Literal>]
let TabQueryParameter = LiveReconnect.TabQueryParameter

/// Phase 3190 — the RFC 6455 private-use close status code (`4410`) the
/// WebSocket transport sends when the host ended the connection by closing its
/// channel (distinct from `1013` Try Again Later, which keeps the connection
/// registered for reconnect).
[<Literal>]
let GoneCloseStatusCode = 4410

/// Phase 2819 — a WebSocket connection as the registry holds it: what a socket
/// that re-attaches needs from the connection. Opaque to a host.
[<Sealed>]
type WsConnection internal (handle: LiveEvent -> LiveAdmission, reattach: int -> WsChannel, isHostClosed: unit -> bool)
    =
    /// Hand an inbound event to the connection; whether it took it.
    member internal _.Handle(ev: LiveEvent) = handle ev
    /// Point the connection at a fresh queue and catch the client up from its
    /// last-applied sequence; that queue, for the new socket to drain.
    member internal _.Reattach(lastSeq: int) = reattach lastSeq
    /// Phase 3190 — true once the host ended this connection by closing its
    /// channel (`request.Channel.Close()`).
    member internal _.IsHostClosed() = isHostClosed ()

/// The tab id the request names on the query, checked by the core's
/// `LiveReconnect.parseTab` (the SSE backend's rule): `Error ()` is refused 400.
let private tryTab (ctx: HttpContext) : Result<string option, unit> =
    match ctx.Request.Query.TryGetValue TabQueryParameter with
    | true, v when v.Count > 0 -> Some(string v)
    | _ -> None
    |> LiveReconnect.parseTab

/// The client's last-applied `Frame.Seq`, from `?lastSeq=`; `None` when absent
/// or not one integer (the upgrade then opens a fresh session).
let private lastSeqOf (ctx: HttpContext) : int option =
    match ctx.Request.Query.TryGetValue LastSeqQueryParameter with
    | true, v when v.Count = 1 ->
        match Int32.TryParse(string v) with
        | true, lastSeq -> Some lastSeq
        | _ -> None
    | _ -> None

/// The id the request's correlation cookie binds to the request principal
/// (Phase 787): `None` for a missing, forged or cross-principal cookie.
let private boundId (config: LiveWsConfig<'Model, 'Msg>) (principal: string) (ctx: HttpContext) : string option =
    match ctx.Request.Cookies.TryGetValue config.CookieName with
    | true, token ->
        match token with
        | null -> None
        | t -> ConnToken.verify config.Secret principal t
    | _ -> None

/// Mint a principal-bound connection token and set it as the correlation cookie
/// (Phase 787). The cookie is hardened exactly as the SSE backend hardens its
/// own: HttpOnly (no script access), Secure (HTTPS only), SameSite=Strict.
///
/// SameSite=Strict is what closes cross-site WebSocket hijacking here. A browser
/// applies no same-origin policy to a WS handshake, so an attacker page can open
/// a socket to this server; with a Strict cookie the handshake carries no token,
/// so the upgrade is refused. The Go helper closes the same class from the other
/// side with an Origin allowlist — two hosts, one threat, and neither relies on
/// the other.
/// A token request naming its tab keeps the id its cookie already carries
/// (Phase 2819, as an SSE stream naming its tab does since Phase 1928), so the
/// tabs of one browser share one principal-bound id and are told apart by their
/// tab; a tabless request mints a fresh id. A malformed tab id is refused 400.
let private headerValues (ctx: HttpContext) (name: string) : string list =
    match ctx.Request.Headers.TryGetValue name with
    | true, values when values.Count > 0 ->
        [ for i in 0 .. values.Count - 1 ->
              match values.[i] with
              | null -> ""
              | s -> s ]
    | _ -> []

let private originRequestOf (ctx: HttpContext) : OriginRequest =
    let requestOrigin =
        if ctx.Request.Host.HasValue && not (String.IsNullOrWhiteSpace ctx.Request.Scheme) then
            Some(sprintf "%s://%s" ctx.Request.Scheme ctx.Request.Host.Value)
        else
            None

    { RequestOrigin = requestOrigin
      OriginHeaders = headerValues ctx "Origin"
      SecFetchSiteHeaders = headerValues ctx "Sec-Fetch-Site" }

let private reportOriginRefusal (config: LiveWsConfig<'Model, 'Msg>) (ctx: HttpContext) (reason: OriginRefusal) =
    let loggerFactory =
        match box ctx.RequestServices with
        | :? IServiceProvider as sp ->
            match sp.GetService typeof<ILoggerFactory> with
            | :? ILoggerFactory as lf -> Some lf
            | _ -> None
        | _ -> None

    match loggerFactory with
    | Some lf ->
        let logger = lf.CreateLogger "Fuaran.UI.ServerDriven"
        logger.LogWarning("Fuaran live WebSocket request rejected: {Reason}", OriginRefusal.describe reason)
    | None -> eprintfn "[Fuaran] live WebSocket request rejected: %s" (OriginRefusal.describe reason)

    config.OnOriginRejected reason

/// Phase 3356 — validate the request's `Origin` and `Sec-Fetch-Site` through
/// the shared core `OriginCheck.check`, reporting any refusal to the logger
/// and `config.OnOriginRejected`.
let private isOriginAllowed (config: LiveWsConfig<'Model, 'Msg>) (ctx: HttpContext) : bool =
    let policy: OriginPolicy =
        { AllowedOrigins = config.AllowedOrigins
          AllowNonBrowserCallers = config.AllowNonBrowserCallers }

    match OriginCheck.check policy (originRequestOf ctx) with
    | Ok() -> true
    | Error reason ->
        reportOriginRefusal config ctx reason
        false

let private clientAddress (ctx: HttpContext) : string =
    match ctx.Connection.RemoteIpAddress with
    | null -> "<in-process>"
    | ip when ip.IsIPv4MappedToIPv6 -> ip.MapToIPv4().ToString()
    | ip -> ip.ToString()

/// Accept the WebSocket with `KeepAliveInterval` / `KeepAliveTimeout` wired
/// from `config.Limits.HeartbeatInterval` (Phase 3361). Setting BOTH interval
/// and a positive timeout makes .NET `ManagedWebSocket` emit RFC 6455 Ping
/// control frames (`0x89`) rather than unsolicited Pongs (`0x8A`) and abort
/// peers that stop answering Pong past `heartbeatMissMultiplier * interval`.
/// Because RFC 6455 Ping/Pong is handled beneath `ReceiveAsync`, heartbeats
/// never reset application-level `IdleTimeout`.
let private acceptWebSocket (config: LiveWsConfig<'Model, 'Msg>) (ctx: HttpContext) : Task<WebSocket> =
    let interval = config.Limits.HeartbeatInterval
    let acceptCtx = WebSocketAcceptContext()

    if interval > TimeSpan.Zero then
        acceptCtx.KeepAliveInterval <- Nullable interval
        acceptCtx.KeepAliveTimeout <- Nullable(LiveConnectionLimiter.KeepAliveTimeoutFor interval)
    else
        acceptCtx.KeepAliveInterval <- Nullable Timeout.InfiniteTimeSpan

    ctx.WebSockets.AcceptWebSocketAsync acceptCtx

let private tokenHandler (config: LiveWsConfig<'Model, 'Msg>) (ctx: HttpContext) : Task =
    task {
        if not (isOriginAllowed config ctx) then
            ctx.Response.StatusCode <- 403 // Forbidden — cross-origin token mint refused
        else
            match tryTab ctx with
            | Error() -> ctx.Response.StatusCode <- 400 // Bad Request — malformed tab id
            | Ok tab ->
                let principal = config.ResolvePrincipal ctx

                let connId =
                    match tab, boundId config principal ctx with
                    | Some _, Some id -> id
                    | _ -> Guid.NewGuid().ToString("N")

                // The mint is a GET: no cache may keep a response that carries a token.
                ctx.Response.Headers.CacheControl <- StringValues "no-store"

                ctx.Response.Cookies.Append(
                    config.CookieName,
                    ConnToken.sign config.Secret principal connId,
                    CookieOptions(HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict)
                )

                ctx.Response.StatusCode <- 204
    }
    :> Task

/// Send a close frame with `status` and return (Phase 1928): `CloseAsync` would
/// then wait for the peer's own close frame, which a hostile peer never sends,
/// until the request aborted. The socket is torn down when its loops end either
/// way, so a close frame that cannot be sent (the peer is gone, or a frame is
/// mid-send) is not an error worth keeping.
let private closeOutput
    (ws: WebSocket)
    (status: WebSocketCloseStatus)
    (description: string)
    (token: CancellationToken)
    =
    task {
        try
            do! ws.CloseOutputAsync(status, description, token)
        with
        | :? WebSocketException
        | :? InvalidOperationException -> ()
    }

/// Phase 3119 — the close status a refused event is told with: `1013`, "try
/// again later", which `WebSocketCloseStatus` does not name.
let private TryAgainLater: WebSocketCloseStatus = enum 1013

/// Phase 3190 — the close status sent when the host ended the connection by
/// closing its channel: `4410` (RFC 6455 private-use gone code, distinct from
/// `1013` Try Again Later).
let private Gone: WebSocketCloseStatus = enum GoneCloseStatusCode

/// Run one accepted socket until it ends: the send pump drains `queue`, the
/// receive loop routes each inbound event to `handle`, under the `connId` the
/// verified token bound to this principal (Phase 787). Both loops run on a token
/// linked to the request's, so whichever ends first can end the other (Phase
/// 1928): cancelling a pending `ReceiveAsync` / `SendAsync` aborts the socket,
/// so neither loop can be left waiting on a peer that will never answer. An
/// event `handle` refuses (Phase 3119) closes the socket with `1013`; a
/// host-initiated channel close (Phase 3190) closes the socket with `4410`.
let private pump
    (config: LiveWsConfig<'Model, 'Msg>)
    (ctx: HttpContext)
    (ws: WebSocket)
    (connId: string)
    (queue: WsChannel)
    (handle: LiveEvent -> LiveAdmission)
    (isHostClosed: unit -> bool)
    : Task =
    task {
        use lifetime = CancellationTokenSource.CreateLinkedTokenSource ctx.RequestAborted
        let token = lifetime.Token
        let idleTimeout = config.Limits.IdleTimeout
        let enforceIdle = idleTimeout > TimeSpan.Zero
        use idleCts = new CancellationTokenSource()

        use recvLinked =
            CancellationTokenSource.CreateLinkedTokenSource(token, idleCts.Token)

        let recvToken = if enforceIdle then recvLinked.Token else token

        let touchIdle () =
            if enforceIdle then
                try
                    idleCts.CancelAfter idleTimeout
                with :? ObjectDisposedException ->
                    ()

        touchIdle ()

        let sendPump =
            task {
                let reader = queue.Reader

                try
                    // Drain until the client disconnects or the queue completes (a
                    // host `Close`, or the Phase 212 bounded-overflow close — the
                    // pump must END then, so the socket closes and the client
                    // reconnect-replays, rather than spin on a completed queue).
                    // The `Frame` binding is scoped inside the `TryRead` success
                    // arm — no `Unchecked.defaultof` sentinel (Phase 212).
                    let mutable pumping = true

                    while pumping && not token.IsCancellationRequested do
                        let! more = reader.WaitToReadAsync(token).AsTask()

                        if more then
                            let mutable pending = true

                            while pending do
                                match reader.TryRead() with
                                | true, frame ->
                                    let bytes = Encoding.UTF8.GetBytes(FrameWire.encodeJson frame)

                                    do! ws.SendAsync(ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token)
                                    touchIdle ()
                                | false, _ -> pending <- false
                        else
                            pumping <- false // queue completed — end the pump

                    // Phase 3190 — when the queue completed because the host
                    // closed `request.Channel`, tell the client the connection
                    // is gone (`4410`, distinct from `1013` Try Again Later).
                    if not token.IsCancellationRequested && isHostClosed () then
                        do! closeOutput ws Gone "the host ended the connection" token
                with
                | :? OperationCanceledException -> ()
                // A send to a peer that dropped fails here; it ends the pump as a
                // disconnect does, observed rather than left on a faulted task.
                | :? WebSocketException -> ()
            }

        let recvLoop =
            task {
                // Phase 3036 — rent both the per-read chunk buffer and any multi-fragment
                // accumulator from `ArrayPool<byte>.Shared`, returning the accumulator on
                // `EndOfMessage` so single-frame messages copy nothing and large fragmented
                // messages never leave a retained LOH `MemoryStream` on an open socket.
                let buffer = ArrayPool<byte>.Shared.Rent 8192
                let mutable acc: byte[] option = None
                let mutable accLen = 0

                let maxIntCap =
                    int (min (int64 (Int32.MaxValue - 64)) (max 0L config.MaxMessageBytes))

                let releaseAcc () =
                    match acc with
                    | Some rented ->
                        acc <- None
                        accLen <- 0
                        ArrayPool<byte>.Shared.Return(rented, false)
                    | None -> accLen <- 0

                try
                    try
                        let mutable go = true

                        while go && not token.IsCancellationRequested do
                            touchIdle ()
                            let! result = ws.ReceiveAsync(ArraySegment<byte>(buffer, 0, 8192), recvToken)
                            touchIdle ()

                            if result.MessageType = WebSocketMessageType.Close then
                                go <- false
                            elif
                                config.MaxMessageBytes < 0L
                                || int64 accLen + int64 result.Count > config.MaxMessageBytes
                                || accLen + result.Count > maxIntCap
                            then
                                // Phase 787 — bound the accumulator. Checked BEFORE the
                                // write, so the over-cap chunk is never buffered.
                                releaseAcc ()

                                eprintfn
                                    "[Fuaran] WebSocket inbound message exceeded %d bytes on conn %s; closing"
                                    config.MaxMessageBytes
                                    connId

                                do!
                                    closeOutput
                                        ws
                                        WebSocketCloseStatus.MessageTooBig
                                        "inbound message exceeds the configured budget"
                                        token

                                go <- false
                            else
                                let messageJson =
                                    if accLen = 0 && result.EndOfMessage then
                                        Some(Encoding.UTF8.GetString(buffer, 0, result.Count))
                                    else
                                        let needed = accLen + result.Count

                                        let target =
                                            match acc with
                                            | Some existing when existing.Length >= needed -> existing
                                            | Some existing ->
                                                let nextCap = min maxIntCap (max needed (existing.Length * 2))
                                                let grown = ArrayPool<byte>.Shared.Rent nextCap
                                                Buffer.BlockCopy(existing, 0, grown, 0, accLen)
                                                ArrayPool<byte>.Shared.Return(existing, false)
                                                acc <- Some grown
                                                grown
                                            | None ->
                                                let initCap = min maxIntCap (max needed 8192)
                                                let fresh = ArrayPool<byte>.Shared.Rent initCap
                                                acc <- Some fresh
                                                fresh

                                        Buffer.BlockCopy(buffer, 0, target, accLen, result.Count)
                                        accLen <- needed

                                        if result.EndOfMessage then
                                            let decoded = Encoding.UTF8.GetString(target, 0, accLen)
                                            releaseAcc ()
                                            Some decoded
                                        else
                                            None

                                match messageJson with
                                | None -> ()
                                | Some json ->
                                    // A malformed payload must not tear down the receive
                                    // loop. The shared guarded parse (Phase 211) returns
                                    // None for a non-JSON body — skip it, keep the socket
                                    // alive; both transports fail identically here.
                                    let refused =
                                        try
                                            match Inbound.tryParseLiveEvent connId json with
                                            | Some ev -> handle ev = LiveAdmission.Refused
                                            | None ->
                                                eprintfn
                                                    "[Fuaran] WebSocket inbound parse failed for conn %s; skipping malformed message"
                                                    connId

                                                false
                                        with ex when not (ex :? OperationCanceledException) ->
                                            eprintfn
                                                "[Fuaran] WebSocket inbound handling failed for conn %s; skipping message: %s"
                                                connId
                                                ex.Message

                                            false

                                    if refused then
                                        eprintfn
                                            "[Fuaran] WebSocket inbound event refused by the connection on conn %s; closing"
                                            connId

                                        do! closeOutput ws TryAgainLater "the connection refused the event" token
                                        go <- false
                    with
                    | :? OperationCanceledException when
                        enforceIdle
                        && idleCts.IsCancellationRequested
                        && not token.IsCancellationRequested
                        ->
                        do! closeOutput ws WebSocketCloseStatus.NormalClosure "idle timeout" CancellationToken.None
                    | :? OperationCanceledException -> ()
                    // A receive from a peer that dropped without a close frame
                    // fails here; it ends the loop as a close does.
                    | :? WebSocketException -> ()
                finally
                    releaseAcc ()
                    ArrayPool<byte>.Shared.Return(buffer, false)
            }

        // Whichever loop ended first, end the other (Phase 1928): close THIS
        // socket's queue (the pump's exit — never the connection's relay, which a
        // reconnect re-attaches to), cancel the shared token (the receive's exit
        // — it aborts the socket), and await both, so neither is left running,
        // and neither faults unobserved. `WhenAny` never throws, so the teardown
        // always runs.
        let! _ = Task.WhenAny(sendPump, recvLoop)
        (queue :> IFuaranLiveChannel).Close()
        lifetime.Cancel()
        let! _ = Task.WhenAll(sendPump, recvLoop)
        ()
    }
    :> Task

/// A socket that re-attached to the connection registered under `key` (Phase
/// 2819): the connection swaps in this socket's queue and catches it up from
/// `lastSeq` — replay, or one re-baseline — before the loops start. Whatever
/// ends it, the socket detaches in `finally`, so nothing outlives it but the
/// connection's reconnect grace.
let private serveReattached
    (config: LiveWsConfig<'Model, 'Msg>)
    (registry: LiveConnectionRegistry<WsConnection>)
    (ctx: HttpContext)
    (key: string)
    (stream: obj)
    (conn: WsConnection)
    (lastSeq: int)
    (releaseSlot: unit -> unit)
    : Task =
    task {
        try
            let! ws = acceptWebSocket config ctx
            let queue = conn.Reattach lastSeq
            do! pump config ctx ws key queue conn.Handle conn.IsHostClosed
        finally
            registry.Detach(key, stream)
            releaseSlot ()
    }
    :> Task

/// Phase 3119 / 3190 — the result of opening a connection for a request whose
/// transport checks passed. Called BEFORE the socket is accepted.
type private OpenOutcome =
    | Aborted
    | Refused of LiveOpenRefusal
    | Faulted
    | Opened of LiveHostConnection

type private Opener = HttpContext -> LiveConnectionRequest -> Task<OpenOutcome>

/// Phase 3190 — log an unhandled factory throw via `ILoggerFactory`, falling
/// back to stderr when no logger factory is registered.
let private logOpenFault (ctx: HttpContext) (connId: string) (ex: exn) =
    let loggerFactory =
        match box ctx.RequestServices with
        | :? IServiceProvider as sp ->
            match sp.GetService typeof<ILoggerFactory> with
            | :? ILoggerFactory as lf -> Some lf
            | _ -> None
        | _ -> None

    match loggerFactory with
    | Some lf ->
        let logger = lf.CreateLogger "Fuaran.UI.ServerDriven"
        logger.LogError(ex, "Fuaran live WebSocket connection factory failed on conn {ConnId}", connId)
    | None -> eprintfn "[Fuaran] live WebSocket connection factory failed on conn %s: %s" connId ex.Message

/// Run `opener`, turning an unhandled non-cancellation throw into `Faulted`
/// (logged at `Error`) while preserving request-abort cancellation as `Aborted`.
let private runOpener (opener: Opener) (ctx: HttpContext) (request: LiveConnectionRequest) : Task<OpenOutcome> =
    task {
        try
            return! opener ctx request
        with
        | :? OperationCanceledException when ctx.RequestAborted.IsCancellationRequested -> return Aborted
        | ex ->
            logOpenFault ctx request.Key ex
            return Faulted
    }

/// The built-in remote session over a freshly opened `LiveSession` (and its
/// effect outbox, when the session's update returns awaited effects).
let private connectSession
    (config: LiveWsConfig<'Model, 'Msg>)
    (request: LiveConnectionRequest)
    (session: LiveSession<'Model, 'Msg>)
    (outbox: EffectOutbox<'Msg> option)
    : Result<LiveHostConnection, LiveOpenRefusal> =
    let key = request.Key
    let remotePrincipal = RemoteSession.principalOf request.Principal

    match
        RemoteSession.Open(
            key,
            session,
            request.Channel,
            remoteChannel = config.Channel,
            principal = remotePrincipal,
            suppressInitialBaseline = true,
            queueCapacity = max 1 config.Limits.InboundQueueCapacity,
            historyCapacity = max 0 config.Limits.ReplayHistoryCapacity,
            startImmediately = false
        )
    with
    | Error refusal -> Error(RemoteSession.toOpenRefusal refusal)
    | Ok conn ->
        request.Lifetime.Register(Action(fun () -> conn.Close())) |> ignore

        match outbox with
        | Some effects ->
            conn.EnableEffects(
                effects,
                (fun ex -> eprintfn "[Fuaran] WebSocket live effect failed on conn %s: %s" key ex.Message),
                request.Lifetime
            )
        | None -> ()

        config.ConfigureConnection request.Principal conn
        conn.Start()

        // A client that reports a last-applied sequence is reconnecting, but not
        // to this connection (its own was evicted, or another socket holds it):
        // its DOM belongs to a session this one is not. Re-baseline it unless
        // `ConfigureConnection` already pushed a restored frame.
        if request.LastSeq.IsSome && conn.Frame = 1L then
            conn.Reattach(-1, ignore)

        Ok(conn.ToHostConnection())

/// The opener of the session-taking maps: admit the connection's principal on
/// `config.Channel` first, await `openSession`, then open the `RemoteSession`.
let private sessionOpener
    (config: LiveWsConfig<'Model, 'Msg>)
    (openSession: CancellationToken -> Task<(LiveSession<'Model, 'Msg> * EffectOutbox<'Msg> option) option>)
    : Opener =
    fun ctx request ->
        task {
            match RemoteSession.principalOf request.Principal, config.Channel.Anonymous with
            | None, None -> return Refused(RemoteSession.toOpenRefusal Fuaran.MVU.Remote.Refusal.Anonymous)
            | _ ->
                match! openSession ctx.RequestAborted with
                | None -> return Aborted
                | Some(session, outbox) ->
                    match connectSession config request session outbox with
                    | Ok conn -> return Opened conn
                    | Error refusal -> return Refused refusal
        }

/// Phase 3190 — the opener of `mapFuaranLiveWebSocketHostedWithRefusal`: await
/// the host's refusing factory.
let private hostOpenerWithRefusal (connect: LiveHostConnectionOpener) : Opener =
    fun ctx request ->
        task {
            match! LiveHostConnection.tryStart ctx.RequestAborted connect request with
            | None -> return Aborted
            | Some(Error refusal) -> return Refused refusal
            | Some(Ok conn) -> return Opened conn
        }

/// Phase 3119 — the opener of `mapFuaranLiveWebSocketHosted`: await the
/// host's factory.
let private hostOpener (connect: LiveHostConnectionFactory) : Opener =
    hostOpenerWithRefusal (fun req ->
        async {
            let! conn = connect req
            return Ok conn
        })

/// A socket over a freshly opened connection: the first visit, or a reconnect
/// that could not re-attach. The connection is built over a relay a reconnect
/// re-attaches to, and lives until the registry evicts it — not until this
/// socket ends (Phase 2819).
///
/// A tabbed socket replaces a connection registered under its key (the same
/// tab, starting over). A tabless one replaces only a detached connection: an
/// attached one may belong to another socket sharing the cookie, and replacing
/// it would end that socket. When another socket holds the key, the tabless
/// socket's connection lives and dies with the socket, unregistered.
let private serveFresh
    (config: LiveWsConfig<'Model, 'Msg>)
    (registry: LiveConnectionRegistry<WsConnection>)
    (ctx: HttpContext)
    (request: LiveConnectionRequest)
    (stream: obj)
    (relay: RelayChannel<WsChannel>)
    (evict: unit -> unit)
    (isHostClosed: unit -> bool)
    (registerHandle: WsConnection -> bool)
    (conn: LiveHostConnection)
    : Task =
    task {
        let key = request.Key
        // The queue THIS socket drains, taken before the connection is
        // registered: a reconnect that re-attaches later swaps in its own queue
        // and closes this one, which ends this socket rather than sharing it.
        let queue = relay.Current

        let handle =
            WsConnection(conn.Handle, (fun last -> relay.Reattach(conn, last)), isHostClosed)

        let mutable registered = false

        try
            let! ws = acceptWebSocket config ctx
            registered <- registerHandle handle
            do! pump config ctx ws key queue conn.Handle isHostClosed
        finally
            if registered then
                registry.Detach(key, stream)
            else
                evict ()
    }
    :> Task

/// A socket that opens a connection: the first visit, or a reconnect that could
/// not re-attach. Phase 2170 / 3190 — the connection is opened (`opener`, which
/// may await) BEFORE the socket is accepted: a factory that never answers,
/// declines with a `LiveOpenRefusal`, or throws holds an un-upgraded request
/// that ends cleanly with no accepted socket, no cookie, and nothing registered.
let private openFresh
    (config: LiveWsConfig<'Model, 'Msg>)
    (opener: Opener)
    (registry: LiveConnectionRegistry<WsConnection>)
    (ctx: HttpContext)
    (principal: string)
    (key: string)
    (tab: string option)
    (stream: obj)
    (lastSeq: int option)
    (releaseSlot: unit -> unit)
    : Task =
    let queueCapacity = max 1 config.Limits.OutboundQueueCapacity
    let relay = RelayChannel(fun () -> WsChannel(capacity = queueCapacity))
    let lifetime = new CancellationTokenSource()
    let mutable evicted = 0
    let mutable hostClosed = 0
    let mutable registeredHandle: WsConnection option = None

    let evict () =
        if Interlocked.Exchange(&evicted, 1) = 0 then
            (relay :> IFuaranLiveChannel).Close()
            lifetime.Cancel()

    let isHostClosed () = Volatile.Read(&hostClosed) <> 0

    let registerHandle (handle: WsConnection) : bool =
        if isHostClosed () then
            false
        else
            Volatile.Write(&registeredHandle, Some handle)

            let registered =
                match tab with
                | Some _ ->
                    registry.AddAttached(key, handle, stream, evict)
                    true
                | None -> registry.TryAddAttached(key, handle, stream, evict)

            if not registered then
                Volatile.Write(&registeredHandle, None)
                false
            elif isHostClosed () then
                match registry.TryGet key with
                | Some current when obj.ReferenceEquals(current, handle) -> registry.Remove key
                | _ -> ()

                evict ()
                false
            else
                true

    // Phase 3190 — `relay` stays internal to the endpoint; the channel handed
    // to the host wraps it so a host-initiated `Close()` removes the connection
    // from the registry immediately rather than holding it for `ReconnectGrace`.
    let hostChannel =
        { new IFuaranLiveChannel with
            member _.Push frame =
                (relay :> IFuaranLiveChannel).Push frame

            member _.Receive handler =
                (relay :> IFuaranLiveChannel).Receive handler

            member _.Close() =
                if Interlocked.Exchange(&hostClosed, 1) = 0 then
                    if Volatile.Read(&evicted) = 0 then
                        match Volatile.Read(&registeredHandle) with
                        | Some h ->
                            match registry.TryGet key with
                            | Some current when obj.ReferenceEquals(current, h) -> registry.Remove key
                            | _ -> ()
                        | None -> ()

                    evict () }

    let request =
        { Principal = principal
          Key = key
          Channel = hostChannel
          LastSeq = lastSeq
          Lifetime = lifetime.Token }

    task {
        try
            match! runOpener opener ctx request with
            | Aborted -> evict () // the client went away before its connection existed
            | Refused refusal ->
                evict ()
                ctx.Response.StatusCode <- LiveOpenRefusal.statusCode refusal
            | Faulted ->
                evict ()

                if not ctx.Response.HasStarted then
                    ctx.Response.StatusCode <- 500
            | Opened conn ->
                do! serveFresh config registry ctx request stream relay evict isHostClosed registerHandle conn
        finally
            releaseSlot ()
    }
    :> Task

/// The upgrade handler. Not a `task` itself: every branch that awaits is its own
/// `Task`-returning function, so each state machine stays statically compilable
/// (FS3511 in an optimised build otherwise).
let private handle
    (config: LiveWsConfig<'Model, 'Msg>)
    (opener: Opener)
    (registry: LiveConnectionRegistry<WsConnection>)
    (limiter: LiveConnectionLimiter)
    (ctx: HttpContext)
    : Task =
    let refuse (status: int) =
        ctx.Response.StatusCode <- status
        Task.CompletedTask

    if not ctx.WebSockets.IsWebSocketRequest then
        refuse 400
    elif not (isOriginAllowed config ctx) then
        refuse 403 // Forbidden — cross-origin / sibling-subdomain CSWSH refused pre-accept
    else
        match tryTab ctx with
        | Error() -> refuse 400 // Bad Request — malformed tab id
        | Ok tab ->
            let principal = config.ResolvePrincipal ctx

            match boundId config principal ctx with
            | None -> refuse 401 // Unauthorized — unbound / forged connId
            | Some id ->
                match limiter.TryAcquire(clientAddress ctx, principal) with
                | None -> refuse 429 // Too Many Requests — global, per-address or per-principal cap reached
                | Some releaseSlot ->
                    let key = LiveReconnect.connectionKey id tab
                    let lastSeq = lastSeqOf ctx
                    let stream = obj ()

                    let reattach =
                        lastSeq
                        |> Option.bind (fun last ->
                            registry.TryReattach(key, stream, tab.IsSome, (fun _ -> true))
                            |> Option.map (fun conn -> conn, last))

                    match reattach with
                    | Some(conn, last) -> serveReattached config registry ctx key stream conn last releaseSlot
                    | None -> openFresh config opener registry ctx principal key tab stream lastSeq releaseSlot

/// The two endpoints every map shares, over `opener`.
let private mapWith (app: IEndpointRouteBuilder) (config: LiveWsConfig<'Model, 'Msg>) (opener: Opener) =
    let registry = LiveConnectionRegistry<WsConnection>()
    let limiter = LiveConnectionLimiter config.Limits
    app.MapGet(config.TokenPath, RequestDelegate(tokenHandler config)) |> ignore

    app.MapGet(config.Path, RequestDelegate(handle config opener registry limiter))
    |> ignore

    registry

/// Map the Fuaran WebSocket live endpoints onto an `IEndpointRouteBuilder`. The
/// host must have called `app.UseWebSockets()`. Returns the connection registry
/// (Phase 2819), as `mapFuaranLive` returns the SSE backend's: its `Count` and
/// `ReconnectGrace` are the host's to read and set.
///
/// TWO endpoints since Phase 787, mirroring the SSE backend's shape: `TokenPath`
/// mints the principal-bound connection token, `Path` upgrades to the socket and
/// refuses anything not carrying it. A client opens the socket by fetching the
/// token first (same-origin, credentials included) and then connecting; it
/// reconnects by opening the socket again with `?lastSeq=` (and its `?tab=`),
/// without fetching a tabless token in between.
let mapFuaranLiveWebSocket
    (app: IEndpointRouteBuilder)
    (config: LiveWsConfig<'Model, 'Msg>)
    : LiveConnectionRegistry<WsConnection> =
    mapWith app config (sessionOpener config (fun _ -> Task.FromResult(Some(config.MakeSession(), None))))

/// Phase 2170 — `mapFuaranLiveWebSocket` for a session factory that awaits.
/// Identical endpoints, token binding and reconnect; the difference is that the
/// upgrade handler AWAITS `makeSession` before the socket is accepted, without
/// blocking a thread, so a host whose session state lives behind an async store
/// reads it in the factory. A factory returning an `EffectOutbox` (a session
/// built by `Driver.initWithEffects`) has its update's effects awaited in order,
/// bound to the connection's lifetime. A factory that never answers holds only
/// its own request. `config.MakeSession` is not called (`defaultWsAsyncConfig`
/// builds a config for this map).
let mapFuaranLiveWebSocketAsync
    (app: IEndpointRouteBuilder)
    (config: LiveWsConfig<'Model, 'Msg>)
    (makeSession: AsyncSessionFactory<'Model, 'Msg>)
    : LiveConnectionRegistry<WsConnection> =
    mapWith app config (sessionOpener config (fun aborted -> AsyncSessionFactory.start aborted makeSession))

/// Phase 3119 — `mapFuaranLiveWebSocket` for a host that supplies the
/// connection itself (a host that runs its own loop). Identical endpoints,
/// token binding, tab binding, message cap, guarded parse and reconnect: the
/// upgrade handler awaits `connect` with the resolved principal, the connection
/// key, the channel to push through, the client's reported sequence and the
/// connection's lifetime, BEFORE the socket is accepted; a factory that never
/// answers ends with its request. Every message that passes the checks reaches
/// the connection's `Handle`; a `Refused` answer closes the socket with `1013`
/// (try again later), and the client's reconnect within the grace reaches the
/// connection's `Reattach`. `config.MakeSession` is not called
/// (`defaultWsAsyncConfig` builds a config for this map).
let mapFuaranLiveWebSocketHosted
    (app: IEndpointRouteBuilder)
    (config: LiveWsConfig<'Model, 'Msg>)
    (connect: LiveHostConnectionFactory)
    : LiveConnectionRegistry<WsConnection> =
    mapWith app config (hostOpener connect)

/// Phase 3190 — `mapFuaranLiveWebSocketHosted` for a host that may decline to
/// open a connection with one of the closed `LiveOpenRefusal` reasons instead
/// of throwing. On refusal the transport refuses the upgrade pre-accept with
/// `401`, `403`, `404` or `503`, sets no cookie, writes an empty body, releases
/// the limiter slot, and registers nothing. Additive beside
/// `mapFuaranLiveWebSocketHosted`.
let mapFuaranLiveWebSocketHostedWithRefusal
    (app: IEndpointRouteBuilder)
    (config: LiveWsConfig<'Model, 'Msg>)
    (connect: LiveHostConnectionOpener)
    : LiveConnectionRegistry<WsConnection> =
    mapWith app config (hostOpenerWithRefusal connect)
