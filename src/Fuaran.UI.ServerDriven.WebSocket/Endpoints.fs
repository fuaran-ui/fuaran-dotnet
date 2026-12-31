module Fuaran.UI.ServerDriven.WebSocket.Endpoints

open System
open System.Buffers
open System.Collections.Generic
open System.Net.WebSockets
open System.Text
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Routing
open Microsoft.AspNetCore.Builder
open Microsoft.Extensions.Primitives
open Fuaran.UI.ServerDriven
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
/// Phase 3036 — default WebSocket connection and idle budgets.
[<RequireQualifiedAccess>]
module LiveWsDefaults =
    [<Literal>]
    let MaxConnections = 4096

    [<Literal>]
    let MaxConnectionsPerIp = 64

    let IdleTimeout = TimeSpan.FromMinutes 2.0

type LiveWsConfig<'Model, 'Msg> =
    {
        Path: string
        TokenPath: string
        CookieName: string
        Secret: byte[]
        ResolvePrincipal: HttpContext -> string
        MaxMessageBytes: int64
        /// Phase 3036 — explicit `Origin` allowlist (`scheme://host[:port]`). When
        /// empty (default), any request carrying an `Origin` header must match the
        /// request's own `Scheme` + `Host` (closing sibling-subdomain CSWSH where
        /// `SameSite=Strict` cookies still travel across `*.example.com`). When
        /// non-empty, `Origin` is required and must match one of the configured entries.
        AllowedOrigins: string list
        /// Phase 3036 — maximum concurrent active WebSocket upgrades across the endpoint.
        MaxConnections: int
        /// Phase 3036 — maximum concurrent active WebSocket upgrades from one client IP.
        MaxConnectionsPerIp: int
        /// Phase 3036 — maximum idle period without inbound or outbound socket frames.
        IdleTimeout: TimeSpan
        MakeSession: unit -> LiveSession<'Model, 'Msg>
    }

/// Default WS path (`/live/ws`) + token mint path (`/live/ws-token`) + cookie
/// (`fuaran-conn-ws`) + a fresh per-process HMAC secret + the default principal
/// resolver + the SSE path's 1 MB message cap + same-origin CSWSH enforcement +
/// connection/idle limits.
let defaultWsConfig (makeSession: unit -> LiveSession<'Model, 'Msg>) : LiveWsConfig<'Model, 'Msg> =
    { Path = "/live/ws"
      TokenPath = "/live/ws-token"
      CookieName = "fuaran-conn-ws"
      Secret = ConnToken.freshSecret ()
      ResolvePrincipal = defaultResolvePrincipal
      MaxMessageBytes = LiveLimits.defaultMaxInboundBytes
      AllowedOrigins = []
      MaxConnections = LiveWsDefaults.MaxConnections
      MaxConnectionsPerIp = LiveWsDefaults.MaxConnectionsPerIp
      IdleTimeout = LiveWsDefaults.IdleTimeout
      MakeSession = makeSession }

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

/// Phase 2819 — a WebSocket connection as the registry holds it: what a socket
/// that re-attaches needs from the connection. Opaque to a host.
[<Sealed>]
type WsConnection internal (handle: LiveEvent -> LiveAdmission, reattach: int -> WsChannel) =
    /// Hand an inbound event to the connection; whether it took it.
    member internal _.Handle(ev: LiveEvent) = handle ev
    /// Point the connection at a fresh queue and catch the client up from its
    /// last-applied sequence; that queue, for the new socket to drain.
    member internal _.Reattach(lastSeq: int) = reattach lastSeq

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
/// Canonicalize an HTTP(S) origin to `scheme://host[:nonDefaultPort]` (Phase 3036).
/// Rejects `"null"`, relative strings, userinfo, non-root paths, queries and fragments.
let private tryNormalizeOrigin (raw: string) : string option =
    if String.IsNullOrWhiteSpace raw then
        None
    else
        let trimmed = raw.Trim()

        if String.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase) then
            None
        else
            match Uri.TryCreate(trimmed, UriKind.Absolute) with
            | true, NonNull uri when
                (String.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)
                 || String.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                && String.IsNullOrEmpty uri.UserInfo
                && uri.AbsolutePath = "/"
                && String.IsNullOrEmpty uri.Query
                && String.IsNullOrEmpty uri.Fragment
                && not (String.IsNullOrWhiteSpace uri.Host)
                ->
                let scheme = uri.Scheme.ToLowerInvariant()
                let host = uri.Host.ToLowerInvariant()

                if uri.IsDefaultPort then
                    Some(sprintf "%s://%s" scheme host)
                else
                    Some(sprintf "%s://%s:%d" scheme host uri.Port)
            | _ -> None

let private requestOrigin (ctx: HttpContext) : string option =
    if not ctx.Request.Host.HasValue || String.IsNullOrWhiteSpace ctx.Request.Scheme then
        None
    else
        tryNormalizeOrigin (sprintf "%s://%s" ctx.Request.Scheme ctx.Request.Host.Value)

/// Phase 3036 — validate the request's `Origin` header against `config.AllowedOrigins`
/// (or against the request's own `Scheme` + `Host` when `AllowedOrigins` is empty).
let private isOriginAllowed (config: LiveWsConfig<'Model, 'Msg>) (ctx: HttpContext) : bool =
    let hasOrigin, values = ctx.Request.Headers.TryGetValue "Origin"

    if hasOrigin && values.Count > 1 then
        false
    else
        let presented =
            if hasOrigin && values.Count = 1 then
                Some(string values)
            else
                None

        match config.AllowedOrigins with
        | [] ->
            match presented with
            | None -> true
            | Some raw ->
                match tryNormalizeOrigin raw, requestOrigin ctx with
                | Some origin, Some expected -> String.Equals(origin, expected, StringComparison.Ordinal)
                | _ -> false
        | configured ->
            let allowSet = configured |> List.choose tryNormalizeOrigin |> Set.ofList

            match presented |> Option.bind tryNormalizeOrigin with
            | Some origin -> allowSet.Contains origin
            | None -> false

/// Phase 3036 — active WebSocket connection gate enforcing global and per-IP caps.
/// Per-IP entries are removed when their count returns to zero so IP churn never grows memory.
[<Sealed>]
type private WsConnectionLimiter(maxConnections: int, maxConnectionsPerIp: int) =
    let gate = obj ()
    let mutable activeGlobal = 0
    let perIp = Dictionary<string, int>(StringComparer.Ordinal)

    let clientKey (ctx: HttpContext) : string =
        match ctx.Connection.RemoteIpAddress with
        | null -> "<in-process>"
        | ip when ip.IsIPv4MappedToIPv6 -> ip.MapToIPv4().ToString()
        | ip -> ip.ToString()

    member _.TryAcquire(ctx: HttpContext) : (unit -> unit) option =
        if maxConnections <= 0 || maxConnectionsPerIp <= 0 then
            None
        else
            let ip = clientKey ctx

            lock gate (fun () ->
                let currentIp =
                    match perIp.TryGetValue ip with
                    | true, n -> n
                    | false, _ -> 0

                if activeGlobal >= maxConnections || currentIp >= maxConnectionsPerIp then
                    None
                else
                    activeGlobal <- activeGlobal + 1
                    perIp[ip] <- currentIp + 1
                    let mutable released = 0

                    Some(fun () ->
                        if Interlocked.Exchange(&released, 1) = 0 then
                            lock gate (fun () ->
                                activeGlobal <- max 0 (activeGlobal - 1)

                                match perIp.TryGetValue ip with
                                | true, n when n > 1 -> perIp[ip] <- n - 1
                                | true, _ -> perIp.Remove ip |> ignore
                                | false, _ -> ())))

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

/// Run one accepted socket until it ends: the send pump drains `queue`, the
/// receive loop routes each inbound event to `handle`, under the `connId` the
/// verified token bound to this principal (Phase 787). Both loops run on a token
/// linked to the request's, so whichever ends first can end the other (Phase
/// 1928): cancelling a pending `ReceiveAsync` / `SendAsync` aborts the socket,
/// so neither loop can be left waiting on a peer that will never answer. An
/// event `handle` refuses (Phase 3119) closes the socket with `1013`.
let private pump
    (config: LiveWsConfig<'Model, 'Msg>)
    (ctx: HttpContext)
    (ws: WebSocket)
    (connId: string)
    (queue: WsChannel)
    (handle: LiveEvent -> LiveAdmission)
    : Task =
    task {
        use lifetime = CancellationTokenSource.CreateLinkedTokenSource ctx.RequestAborted
        let token = lifetime.Token
        let enforceIdle = config.IdleTimeout > TimeSpan.Zero
        use idleCts = new CancellationTokenSource()

        use recvLinked =
            CancellationTokenSource.CreateLinkedTokenSource(token, idleCts.Token)

        let recvToken = if enforceIdle then recvLinked.Token else token

        let touchIdle () =
            if enforceIdle then
                try
                    idleCts.CancelAfter config.IdleTimeout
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
            let! ws = ctx.WebSockets.AcceptWebSocketAsync()
            let queue = conn.Reattach lastSeq
            do! pump config ctx ws key queue conn.Handle
        finally
            registry.Detach(key, stream)
            releaseSlot ()
    }
    :> Task

/// Phase 3119 — how the upgrade handler opens the connection for a request
/// whose checks passed (host-supplied, or the built-in one over a session);
/// `None` when the client went away before it existed. Called BEFORE the
/// socket is accepted.
type private Opener = HttpContext -> LiveConnectionRequest -> Task<LiveHostConnection option>

/// The built-in connection over a freshly opened session (and its effect
/// outbox, when the session's update returns awaited effects).
let private connectSession
    (request: LiveConnectionRequest)
    (session: LiveSession<'Model, 'Msg>)
    (outbox: EffectOutbox<'Msg> option)
    : LiveHostConnection =
    let key = request.Key
    let conn = LiveConnection(key, session, request.Channel)

    match outbox with
    | Some effects ->
        conn.EnableEffects(
            effects,
            (fun ex -> eprintfn "[Fuaran] WebSocket live effect failed on conn %s: %s" key ex.Message),
            request.Lifetime
        )
    | None -> ()

    // A client that reports a last-applied sequence is reconnecting, but not
    // to this connection (its own was evicted, or another socket holds it):
    // its DOM belongs to a session this one is not. Re-baseline it.
    if request.LastSeq.IsSome then
        conn.Rebaseline()

    LiveHostConnection.ofLiveConnection conn

/// The opener of the session-taking maps: await `openSession`, then build the
/// built-in connection over the session it answers.
let private sessionOpener
    (openSession: CancellationToken -> Task<(LiveSession<'Model, 'Msg> * EffectOutbox<'Msg> option) option>)
    : Opener =
    fun ctx request ->
        task {
            match! openSession ctx.RequestAborted with
            | None -> return None
            | Some(session, outbox) -> return Some(connectSession request session outbox)
        }

/// Phase 3119 — the opener of `mapFuaranLiveWebSocketHosted`: await the
/// host's factory.
let private hostOpener (connect: LiveHostConnectionFactory) : Opener =
    fun ctx request -> LiveHostConnection.start ctx.RequestAborted connect request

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
    (tab: string option)
    (stream: obj)
    (relay: RelayChannel<WsChannel>)
    (evict: unit -> unit)
    (conn: LiveHostConnection)
    : Task =
    task {
        let key = request.Key
        // The queue THIS socket drains, taken before the connection is
        // registered: a reconnect that re-attaches later swaps in its own queue
        // and closes this one, which ends this socket rather than sharing it.
        let queue = relay.Current
        let handle = WsConnection(conn.Handle, (fun last -> relay.Reattach(conn, last)))
        let mutable registered = false

        try
            let! ws = ctx.WebSockets.AcceptWebSocketAsync()

            registered <-
                match tab with
                | Some _ ->
                    registry.AddAttached(key, handle, stream, evict)
                    true
                | None -> registry.TryAddAttached(key, handle, stream, evict)

            do! pump config ctx ws key queue conn.Handle
        finally
            if registered then
                registry.Detach(key, stream)
            else
                evict ()
    }
    :> Task

/// A socket that opens a connection: the first visit, or a reconnect that could
/// not re-attach. Phase 2170 — the connection is opened (`opener`, which may
/// await) BEFORE the socket is accepted: a factory that never answers then
/// holds an un-upgraded request that ends with its client, never an accepted
/// socket with no connection behind it.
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
    let relay = RelayChannel(fun () -> WsChannel())
    let lifetime = new CancellationTokenSource()

    let evict () =
        (relay :> IFuaranLiveChannel).Close()
        lifetime.Cancel()

    let request =
        { Principal = principal
          Key = key
          Channel = relay
          LastSeq = lastSeq
          Lifetime = lifetime.Token }

    task {
        try
            match! opener ctx request with
            | None -> evict () // the client went away before its connection existed
            | Some conn -> do! serveFresh config registry ctx request tab stream relay evict conn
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
    (limiter: WsConnectionLimiter)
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
                match limiter.TryAcquire ctx with
                | None -> refuse 429 // Too Many Requests — global or per-IP connection cap reached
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
    let limiter = WsConnectionLimiter(config.MaxConnections, config.MaxConnectionsPerIp)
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
    mapWith app config (sessionOpener (fun _ -> Task.FromResult(Some(config.MakeSession(), None))))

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
    mapWith app config (sessionOpener (fun aborted -> AsyncSessionFactory.start aborted makeSession))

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
