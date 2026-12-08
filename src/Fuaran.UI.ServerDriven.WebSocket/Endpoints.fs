module Fuaran.UI.ServerDriven.WebSocket.Endpoints

open System
open System.IO
open System.Net.WebSockets
open System.Text
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Routing
open Microsoft.AspNetCore.Builder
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
type LiveWsConfig<'Model, 'Msg> =
    { Path: string
      TokenPath: string
      CookieName: string
      Secret: byte[]
      ResolvePrincipal: HttpContext -> string
      MaxMessageBytes: int64
      MakeSession: unit -> LiveSession<'Model, 'Msg> }

/// Default WS path (`/live/ws`) + token mint path (`/live/ws-token`) + cookie
/// (`fuaran-conn-ws`) + a fresh per-process HMAC secret + the default principal
/// resolver + the SSE path's 1 MB message cap.
let defaultWsConfig (makeSession: unit -> LiveSession<'Model, 'Msg>) : LiveWsConfig<'Model, 'Msg> =
    { Path = "/live/ws"
      TokenPath = "/live/ws-token"
      CookieName = "fuaran-conn-ws"
      Secret = ConnToken.freshSecret ()
      ResolvePrincipal = defaultResolvePrincipal
      MaxMessageBytes = LiveLimits.defaultMaxInboundBytes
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
type WsConnection internal (handle: LiveEvent -> unit, reattach: int -> WsChannel) =
    /// Route an inbound event into the connection's driver.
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
let private tokenHandler (config: LiveWsConfig<'Model, 'Msg>) (ctx: HttpContext) : Task =
    task {
        match tryTab ctx with
        | Error() -> ctx.Response.StatusCode <- 400 // Bad Request — malformed tab id
        | Ok tab ->
            let principal = config.ResolvePrincipal ctx

            let connId =
                match tab, boundId config principal ctx with
                | Some _, Some id -> id
                | _ -> Guid.NewGuid().ToString("N")

            ctx.Response.Cookies.Append(
                config.CookieName,
                ConnToken.sign config.Secret principal connId,
                CookieOptions(HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict)
            )

            ctx.Response.StatusCode <- 204
    }
    :> Task

/// Run one accepted socket until it ends: the send pump drains `queue`, the
/// receive loop routes each inbound event to `handle`, under the `connId` the
/// verified token bound to this principal (Phase 787). Both loops run on a token
/// linked to the request's, so whichever ends first can end the other (Phase
/// 1928): cancelling a pending `ReceiveAsync` / `SendAsync` aborts the socket,
/// so neither loop can be left waiting on a peer that will never answer.
let private pump
    (config: LiveWsConfig<'Model, 'Msg>)
    (ctx: HttpContext)
    (ws: WebSocket)
    (connId: string)
    (queue: WsChannel)
    (handle: LiveEvent -> unit)
    : Task =
    task {
        use lifetime = CancellationTokenSource.CreateLinkedTokenSource ctx.RequestAborted
        let token = lifetime.Token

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
                let buffer = Array.zeroCreate<byte> 8192
                // Accumulate fragmented frames here until EndOfMessage; a single
                // logical message can arrive across multiple ReceiveAsync chunks.
                use ms = new MemoryStream()

                try
                    let mutable go = true

                    while go && not token.IsCancellationRequested do
                        let! result = ws.ReceiveAsync(ArraySegment<byte>(buffer), token)

                        if result.MessageType = WebSocketMessageType.Close then
                            go <- false
                        elif ms.Length + int64 result.Count > config.MaxMessageBytes then
                            // Phase 787 — bound the accumulator. Checked BEFORE the
                            // write, so the over-cap chunk is never buffered: a client
                            // streaming endless fragments is closed at the budget, not
                            // one chunk past it. `MessageTooBig` (1009) is the typed
                            // reason, so a client sees a protocol-level cause rather
                            // than a bare disconnect. This is the SSE path's 1 MB
                            // `413` expressed in the vocabulary this transport has.
                            eprintfn
                                "[Fuaran] WebSocket inbound message exceeded %d bytes on conn %s; closing"
                                config.MaxMessageBytes
                                connId

                            // `CloseOutputAsync` sends the close frame and returns
                            // (Phase 1928): `CloseAsync` would then wait for the
                            // peer's own close frame, which a hostile peer never
                            // sends, until the request aborted. The socket is
                            // torn down when this loop ends either way, so a close
                            // frame that cannot be sent (the peer is gone, or a
                            // frame is mid-send) is not an error worth keeping.
                            try
                                do!
                                    ws.CloseOutputAsync(
                                        WebSocketCloseStatus.MessageTooBig,
                                        "inbound message exceeds the configured budget",
                                        token
                                    )
                            with
                            | :? WebSocketException
                            | :? InvalidOperationException -> ()

                            go <- false
                        else
                            ms.Write(buffer, 0, result.Count)

                            // Only decode + parse once the full message has arrived.
                            if result.EndOfMessage then
                                let json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, int ms.Length)
                                ms.SetLength 0L // reset for the next message

                                // A malformed payload must not tear down the receive
                                // loop. The shared guarded parse (Phase 211) returns
                                // None for a non-JSON body — skip it, keep the socket
                                // alive; both transports fail identically here. The
                                // try/with stays as defence-in-depth for a downstream
                                // Handle throw; cancellation still propagates.
                                try
                                    match Inbound.tryParseLiveEvent connId json with
                                    | Some ev -> handle ev
                                    | None ->
                                        eprintfn
                                            "[Fuaran] WebSocket inbound parse failed for conn %s; skipping malformed message"
                                            connId
                                with ex when not (ex :? OperationCanceledException) ->
                                    eprintfn
                                        "[Fuaran] WebSocket inbound handling failed for conn %s; skipping message: %s"
                                        connId
                                        ex.Message
                with
                | :? OperationCanceledException -> ()
                // A receive from a peer that dropped without a close frame
                // fails here; it ends the loop as a close does.
                | :? WebSocketException -> ()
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
    : Task =
    task {
        try
            let! ws = ctx.WebSockets.AcceptWebSocketAsync()
            let queue = conn.Reattach lastSeq
            do! pump config ctx ws key queue conn.Handle
        finally
            registry.Detach(key, stream)
    }
    :> Task

/// A socket over a freshly opened session (and its effect outbox, when the
/// session's update returns awaited effects): the first visit, or a reconnect
/// that could not re-attach. The connection is built over a relay a reconnect
/// re-attaches to, and its effects run for the CONNECTION's lifetime, which
/// ends when the registry evicts it — not when this socket does (Phase 2819).
///
/// A tabbed socket replaces a connection registered under its key (the same
/// tab, starting over). A tabless one replaces only a detached connection: an
/// attached one may belong to another socket sharing the cookie, and replacing
/// it would end that socket. When another socket holds the key, the tabless
/// socket's session lives and dies with the socket, unregistered.
let private serveFresh
    (config: LiveWsConfig<'Model, 'Msg>)
    (registry: LiveConnectionRegistry<WsConnection>)
    (ctx: HttpContext)
    (key: string)
    (tab: string option)
    (stream: obj)
    (lastSeq: int option)
    (session: LiveSession<'Model, 'Msg>)
    (outbox: EffectOutbox<'Msg> option)
    : Task =
    task {
        let! ws = ctx.WebSockets.AcceptWebSocketAsync()
        let relay = RelayChannel(fun () -> WsChannel())
        // The queue THIS socket drains, taken before the connection is
        // registered: a reconnect that re-attaches later swaps in its own queue
        // and closes this one, which ends this socket rather than sharing it.
        let queue = relay.Current
        let lifetime = new CancellationTokenSource()
        let conn = LiveConnection(key, session, relay)

        match outbox with
        | Some effects ->
            conn.EnableEffects(
                effects,
                (fun ex -> eprintfn "[Fuaran] WebSocket live effect failed on conn %s: %s" key ex.Message),
                lifetime.Token
            )
        | None -> ()

        let evict () =
            (relay :> IFuaranLiveChannel).Close()
            lifetime.Cancel()

        let handle = WsConnection(conn.Handle, (fun last -> relay.Reattach(conn, last)))

        let registered =
            match tab with
            | Some _ ->
                registry.AddAttached(key, handle, stream, evict)
                true
            | None -> registry.TryAddAttached(key, handle, stream, evict)

        // A client that reports a last-applied sequence is reconnecting, but not
        // to this connection (its own was evicted, or another socket holds it):
        // its DOM belongs to a session this one is not. Re-baseline it.
        if lastSeq.IsSome then
            conn.Rebaseline()

        try
            do! pump config ctx ws key queue conn.Handle
        finally
            if registered then
                registry.Detach(key, stream)
            else
                evict ()
    }
    :> Task

/// A socket that opens a session: the first visit, or a reconnect that could
/// not re-attach. Phase 2170 — the session is opened (`openSession`, which may
/// await) BEFORE the socket is accepted: a factory that never answers then holds
/// an un-upgraded request that ends with its client, never an accepted socket
/// with no session behind it.
let private openFresh
    (config: LiveWsConfig<'Model, 'Msg>)
    (openSession: CancellationToken -> Task<(LiveSession<'Model, 'Msg> * EffectOutbox<'Msg> option) option>)
    (registry: LiveConnectionRegistry<WsConnection>)
    (ctx: HttpContext)
    (key: string)
    (tab: string option)
    (stream: obj)
    (lastSeq: int option)
    : Task =
    task {
        match! openSession ctx.RequestAborted with
        | None -> () // the client went away before its session existed
        | Some(session, outbox) -> do! serveFresh config registry ctx key tab stream lastSeq session outbox
    }
    :> Task

/// The upgrade handler. Not a `task` itself: every branch that awaits is its own
/// `Task`-returning function, so each state machine stays statically compilable
/// (FS3511 in an optimised build otherwise).
let private handle
    (config: LiveWsConfig<'Model, 'Msg>)
    (openSession: CancellationToken -> Task<(LiveSession<'Model, 'Msg> * EffectOutbox<'Msg> option) option>)
    (registry: LiveConnectionRegistry<WsConnection>)
    (ctx: HttpContext)
    : Task =
    let refuse (status: int) =
        ctx.Response.StatusCode <- status
        Task.CompletedTask

    if not ctx.WebSockets.IsWebSocketRequest then
        refuse 400
    else
        match tryTab ctx with
        | Error() -> refuse 400 // Bad Request — malformed tab id
        | Ok tab ->
            // Verify the signed connId token against the request principal
            // (Phase 787) BEFORE accepting the socket. Refusing pre-accept is
            // load-bearing: once `AcceptWebSocketAsync` has run the response
            // has been committed as a 101 and there is no status code left to
            // send, so a post-accept check can only close an
            // already-established socket. The same ordering lesson the Go
            // helper's Origin check records — validate while the response is
            // still yours to write.
            //
            // A missing / forged / cross-principal cookie yields no connId and
            // is refused 401, never upgraded — and never re-attached. The
            // connId is then TAKEN FROM THE TOKEN rather than freshly minted,
            // which is what binds this socket to the principal the token was
            // issued to; the tab scopes it (Phase 2819).
            let principal = config.ResolvePrincipal ctx

            match boundId config principal ctx with
            | None -> refuse 401 // Unauthorized — unbound / forged connId
            | Some id ->
                let key = LiveReconnect.connectionKey id tab
                let lastSeq = lastSeqOf ctx
                let stream = obj ()

                // Phase 2819 — a reconnect re-attaches to the session the
                // client had: `lastSeq` present, the cookie re-verified, and
                // that id (scoped by the tab) registered. A tabless reconnect
                // takes over only a connection no socket holds. No session is
                // opened for it: the client's own is still here.
                let reattach =
                    lastSeq
                    |> Option.bind (fun last ->
                        registry.TryReattach(key, stream, tab.IsSome, (fun _ -> true))
                        |> Option.map (fun conn -> conn, last))

                match reattach with
                | Some(conn, last) -> serveReattached config registry ctx key stream conn last
                | None -> openFresh config openSession registry ctx key tab stream lastSeq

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
    let registry = LiveConnectionRegistry<WsConnection>()
    app.MapGet(config.TokenPath, RequestDelegate(tokenHandler config)) |> ignore

    let openSession _ =
        Task.FromResult(Some(config.MakeSession(), None))

    app.MapGet(config.Path, RequestDelegate(handle config openSession registry))
    |> ignore

    registry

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
    let registry = LiveConnectionRegistry<WsConnection>()
    app.MapGet(config.TokenPath, RequestDelegate(tokenHandler config)) |> ignore

    app.MapGet(
        config.Path,
        RequestDelegate(handle config (fun aborted -> AsyncSessionFactory.start aborted makeSession) registry)
    )
    |> ignore

    registry
