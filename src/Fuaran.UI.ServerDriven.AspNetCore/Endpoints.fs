module Fuaran.UI.ServerDriven.AspNetCore.Endpoints

open System
open System.Buffers
open System.Collections.Concurrent
open System.Collections.Generic
open System.IO
open System.Text
open System.Threading
open System.Threading.Channels
open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Routing
open Microsoft.AspNetCore.Builder
open Microsoft.Extensions.Logging
open Microsoft.Extensions.Primitives
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.OriginCheck
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver

// ============================================================================
//  Endpoint wiring (Phase 152, Track D — SSE+POST backend, the v1 default).
//
//  Two endpoints, the thin glue around the tested core (`FrameWire`,
//  `LiveConnection`, `Inbound`, `ConnectionRegistry`):
//
//   GET  StreamPath  — opens the SSE stream. Assigns a connId, binds it to the
//        request principal as a signed token (`ConnToken.sign`, Phase 211), sets
//        the correlation cookie, builds a fresh session + `SseChannel` +
//        `LiveConnection` (composing a default logging sink onto the session's
//        `OnReject` seam, Phase 212 — denials are recorded by default),
//        registers it, then drains the channel's frame queue to the long-lived
//        response (`FrameWire.encodeSse` + flush) until the client disconnects
//        or the bounded queue closes (Phase 212 — a stalled reader is closed,
//        not buffered without limit). When the stream ends, for any reason, its
//        queue is closed and it detaches from the connection (Phase 1928).
//        A GET carrying `Last-Event-ID` (the client's last-applied `Frame.Seq`)
//        whose re-verified cookie names a registered connection RE-ATTACHES to
//        it — the session the client had — and replays what it missed, or
//        re-baselines it when the replay buffer no longer holds all of it.
//        An optional tab id (`?tab=`) scopes the connection to one tab.
//   POST EventPath   — receives one client event. Verifies the signed connId
//        token against the request principal (`ConnToken.verify`, Phase 211;
//        401 on a forged / unbound cookie), guard-parses the body
//        (`Inbound.tryParseLiveEvent`; 400 on a malformed body), then routes it
//        to the registered connection (`Handle` → G1 → driver → frames pushed
//        back down the GET stream). Returns 204 on success.
//
//  No transport type leaks into the core — this module is the only place that
//  knows about ASP.NET. A WebSocket backend is the parallel package.
// ============================================================================

/// Per-app live config. `MakeSession` builds a fresh `LiveSession` per
/// connection (the host wires `RenderFragment` to `Renderer.Server.Render.render`
/// + `CanDispatch` to its policy gate).
///
/// `ResolvePrincipal` (Phase 211) resolves the request's authenticated user id
/// from the `HttpContext` — it is called at stream-open (to bind the connId to
/// the user) and on every inbound POST (to verify that binding). The default
/// reads `ctx.User.Identity.Name` for an authenticated request, `""` otherwise;
/// a host with a richer identity (tenant + user, a claim) supplies its own.
/// **The host must layer auth in front of `/live/*`** — this resolver reflects
/// whatever principal that auth established.
///
/// `Secret` (Phase 211) is the HMAC key the connId token is signed with. It
/// defaults to a fresh per-process key (`ConnToken.freshSecret ()`) — secure by
/// default, but not restart-stable / multi-node; a host that needs those
/// supplies its own stable secret.
///
/// `ConfigureConnection` is the per-connection opt-in hook the host uses to call
/// the `RemoteSession.Enable*` seams (`EnableFormValidation` / `EnableRouting` /
/// `EnableDurability` / `EnableTelemetry`). It runs once on each freshly-opened
/// remote session, before the first inbound event, and (Phase 211) receives the
/// **resolved principal** so the host can thread it into durability
/// (`conn.EnableDurability(store, userId = principal)`), stamping the audit
/// journal's `OpRecord.UserId` with the real user instead of a placeholder.
/// Defaults to a no-op (the plain 152 path).
///
/// `Channel` (Phase 3271) is the `Fuaran.MVU.Remote.Channel` each built-in
/// remote session opens on (`RemoteSession.defaultChannel` by default, admitting
/// anonymous visitors as `Principal.Foreign "anonymous"`). Setting a channel
/// whose `Anonymous` is `None` (`Fuaran.MVU.Remote.Channel.named "..."`) causes
/// `Session.Open` to refuse unauthenticated requests (`ResolvePrincipal`
/// returning `""`) with `Refusal.Anonymous`, which the endpoint answers `401`
/// pre-stream without invoking `MakeSession`, setting a cookie, or registering
/// a connection.
/// `MaxBodyBytes` (Phase 787) caps ONE inbound POST body. Phase 211 introduced
/// this cap as a literal inside the handler; it is a config field now for the
/// same reason `LiveWsConfig` carries one — a budget written inside a handler
/// cannot be compared with the other transport's, so parity between them was
/// unassertable. Defaults to `LiveLimits.defaultMaxInboundBytes` (1 MB), the
/// single place both transports read it from.
///
/// `AllowedOrigins`, `AllowNonBrowserCallers` and `OnOriginRejected` (Phase
/// 3356) configure the shared origin check (`OriginCheck.check`) on inbound
/// event POSTs, matching `LiveWsConfig`. When `AllowedOrigins` is empty
/// (default), only same-origin requests are allowed and requests proving no
/// origin are refused 403 unless `AllowNonBrowserCallers` is `true`. Every
/// origin refusal is logged and reported to `OnOriginRejected`.
///
/// `Limits` (Phase 3361) configures the shared per-instance connection caps
/// (`MaxConnections`, `MaxConnectionsPerAddress`, `MaxConnectionsPerPrincipal`),
/// server-side `IdleTimeout`, keepalive `HeartbeatInterval` (SSE comment frame
/// `: heartbeat\n\n` with no `id:` line), and `OutboundQueueCapacity`, matching
/// `LiveWsConfig.Limits` identically. Any connection-limit refusal answers
/// `429 Too Many Requests`.
type LiveAppConfig<'Model, 'Msg> =
    { StreamPath: string
      EventPath: string
      CookieName: string
      Secret: byte[]
      ResolvePrincipal: HttpContext -> string
      MaxBodyBytes: int64
      AllowedOrigins: string list
      AllowNonBrowserCallers: bool
      OnOriginRejected: OriginRefusal -> unit
      Limits: LiveLimits
      Channel: Fuaran.MVU.Remote.Channel
      MakeSession: unit -> LiveSession<'Model, 'Msg>
      ConfigureConnection: string -> RemoteSession<'Model, 'Msg> -> unit }

/// The default principal resolver: the authenticated user's name, or `""` when
/// the request is unauthenticated (no auth layered, or auth fail-open). Null-safe
/// against a missing `Identity`.
let defaultResolvePrincipal (ctx: HttpContext) : string =
    match ctx.User.Identity with
    | null -> ""
    | identity when not identity.IsAuthenticated -> ""
    | identity -> identity.Name |> Option.ofObj |> Option.defaultValue ""

/// Default paths (`/live/stream`, `/live/event`) + cookie (`fuaran-conn`) + a
/// fresh per-process HMAC secret + the default principal resolver + same-origin
/// enforcement + a no-op connection configurator.
let defaultConfig (makeSession: unit -> LiveSession<'Model, 'Msg>) : LiveAppConfig<'Model, 'Msg> =
    { StreamPath = "/live/stream"
      EventPath = "/live/event"
      CookieName = "fuaran-conn"
      Secret = ConnToken.freshSecret ()
      ResolvePrincipal = defaultResolvePrincipal
      MaxBodyBytes = LiveLimits.defaultMaxInboundBytes
      AllowedOrigins = OriginPolicy.defaultPolicy.AllowedOrigins
      AllowNonBrowserCallers = OriginPolicy.defaultPolicy.AllowNonBrowserCallers
      OnOriginRejected = ignore
      Limits = LiveLimits.defaults
      Channel = RemoteSession.defaultChannel
      MakeSession = makeSession
      ConfigureConnection = fun _ _ -> () }

/// Phase 2170 — `defaultConfig` for a host that maps with `mapFuaranLiveAsync`.
/// Every default is `defaultConfig`'s; `MakeSession` is never called on that
/// path (the async map takes its own factory), and refuses loudly if a
/// synchronous map is handed this config by mistake.
let defaultAsyncConfig<'Model, 'Msg> () : LiveAppConfig<'Model, 'Msg> =
    defaultConfig (fun () ->
        invalidOp
            "this LiveAppConfig was built by defaultAsyncConfig: map it with mapFuaranLiveAsync, which awaits its own session factory")

/// Phase 1928 — the query parameter naming the tab a stream / event belongs to
/// (the core's `LiveReconnect.TabQueryParameter`, shared with the WebSocket
/// backend since Phase 2819).
[<Literal>]
let TabQueryParameter = LiveReconnect.TabQueryParameter

/// Phase 1928 — the header naming the tab an event belongs to (a `fetch` POST
/// can send a header; an `EventSource` GET cannot, so it uses the query).
[<Literal>]
let TabHeader = "X-Fuaran-Tab"

/// The tab id a request names: the `tab` query parameter, else the
/// `X-Fuaran-Tab` header, checked by the core's `LiveReconnect.parseTab` (shared
/// with the WebSocket backend): `Ok None` when it names none; `Error ()` for a
/// malformed value (a repeated parameter included), which the endpoints refuse
/// 400.
let private tryTab (ctx: HttpContext) : Result<string option, unit> =
    let raw =
        match ctx.Request.Query.TryGetValue TabQueryParameter with
        | true, v when v.Count > 0 -> Some(string v)
        | _ ->
            match ctx.Request.Headers.TryGetValue TabHeader with
            | true, v when v.Count > 0 -> Some(string v)
            | _ -> None

    LiveReconnect.parseTab raw

/// The id the request's correlation cookie binds to the request principal
/// (Phase 211): `None` for a missing, forged or cross-principal cookie.
let private boundId (config: LiveAppConfig<'Model, 'Msg>) (principal: string) (ctx: HttpContext) : string option =
    match ctx.Request.Cookies.TryGetValue config.CookieName with
    | true, token ->
        match token with
        | null -> None
        | t -> ConnToken.verify config.Secret principal t
    | _ -> None

/// The client's last-applied `Frame.Seq`, from `Last-Event-ID`.
let private lastEventId (ctx: HttpContext) : int option =
    match ctx.Request.Headers.TryGetValue "Last-Event-ID" with
    | true, v ->
        match Int32.TryParse(string v) with
        | true, lastSeq -> Some lastSeq
        | _ -> None
    | _ -> None

let private streamHeaders (ctx: HttpContext) =
    ctx.Response.ContentType <- "text/event-stream"
    ctx.Response.Headers["Cache-Control"] <- StringValues "no-cache"
    // Disable proxy buffering so frames flush promptly (nginx + friends).
    ctx.Response.Headers["X-Accel-Buffering"] <- StringValues "no"

let private clientAddress (ctx: HttpContext) : string =
    match ctx.Connection.RemoteIpAddress with
    | null -> "<in-process>"
    | ip when ip.IsIPv4MappedToIPv6 -> ip.MapToIPv4().ToString()
    | ip -> ip.ToString()

/// Reference-equated handle allowing `eventHandler` to reset the currently
/// attached SSE stream's idle timeout on inbound client activity without
/// racing against a takeover stream.
[<Sealed>]
type private ActivityEntry(touch: unit -> unit) =
    member _.Touch() = touch ()

/// Wait until `reader` has a frame or completes (`ValueSome more`), or until
/// `heartbeatInterval` elapses with no outbound frame (`ValueNone`). Kept as
/// its own `Task`-returning helper so `drain`'s state machine stays flat and
/// statically compilable.
let private waitForReadOrHeartbeat
    (reader: ChannelReader<Frame>)
    (heartbeatInterval: TimeSpan)
    (streamToken: CancellationToken)
    : Task<ValueOption<bool>> =
    task {
        if heartbeatInterval > TimeSpan.Zero then
            use hbCts = CancellationTokenSource.CreateLinkedTokenSource streamToken
            hbCts.CancelAfter heartbeatInterval

            try
                let! more = reader.WaitToReadAsync(hbCts.Token).AsTask()
                return ValueSome more
            with :? OperationCanceledException when not streamToken.IsCancellationRequested ->
                return ValueNone
        else
            let! more = reader.WaitToReadAsync(streamToken).AsTask()
            return ValueSome more
    }

/// Drain `channel` to the response until the client disconnects, `IdleTimeout`
/// elapses without application activity, or the queue completes (a host
/// `Close`, a re-attach that took the connection over, or the Phase 212
/// bounded-overflow close — the stream must END then, so the client
/// reconnect-replays, rather than spin on a completed queue). While quiet,
/// emits SSE comment heartbeats (`: heartbeat\n\n`, no `id:` line so
/// `Last-Event-ID` is untouched) every `HeartbeatInterval` without resetting
/// `IdleTimeout`. Whatever ends it — a write that fails included — the queue is
/// closed, `stream` detaches from the connection, and its limiter slot is
/// released in `finally`.
let private drain
    (config: LiveAppConfig<'Model, 'Msg>)
    (ctx: HttpContext)
    (registry: ConnectionRegistry)
    (activity: ConcurrentDictionary<string, ActivityEntry>)
    (connId: string)
    (stream: obj)
    (channel: SseChannel)
    (releaseSlot: unit -> unit)
    : Task =
    task {
        let reader = channel.Reader
        let token = ctx.RequestAborted
        let limits = config.Limits
        let enforceIdle = limits.IdleTimeout > TimeSpan.Zero
        use idleCts = new CancellationTokenSource()

        use streamLinked =
            CancellationTokenSource.CreateLinkedTokenSource(token, idleCts.Token)

        let streamToken = if enforceIdle then streamLinked.Token else token

        let touchIdle () =
            if enforceIdle then
                try
                    idleCts.CancelAfter limits.IdleTimeout
                with :? ObjectDisposedException ->
                    ()

        let entry = ActivityEntry touchIdle
        activity[connId] <- entry
        touchIdle ()

        try
            try
                do! ctx.Response.Body.FlushAsync streamToken

                // The `Frame` binding is scoped inside the `TryRead` success arm
                // — no `Unchecked.defaultof` sentinel (Phase 212).
                let mutable streaming = true

                while streaming && not streamToken.IsCancellationRequested do
                    let! ready = waitForReadOrHeartbeat reader limits.HeartbeatInterval streamToken

                    match ready with
                    | ValueNone ->
                        // Emit SSE comment heartbeat (no `id:` line -> Last-Event-ID
                        // untouched). Deliberately does NOT reset `idleCts` so
                        // heartbeats keep intermediate proxies alive without
                        // defeating server-side `IdleTimeout`.
                        do! ctx.Response.WriteAsync(LiveLimits.sseHeartbeatFrame, streamToken)
                        do! ctx.Response.Body.FlushAsync streamToken
                    | ValueSome true ->
                        let mutable pending = true

                        while pending do
                            match reader.TryRead() with
                            | true, frame ->
                                do! ctx.Response.WriteAsync(FrameWire.encodeSse frame, streamToken)
                                do! ctx.Response.Body.FlushAsync streamToken
                                touchIdle ()
                            | false, _ -> pending <- false
                    | ValueSome false -> streaming <- false // queue completed — end the stream
            with :? OperationCanceledException ->
                () // client disconnected or idle timeout elapsed — normal teardown
        finally
            activity.TryRemove(KeyValuePair(connId, entry)) |> ignore
            (channel :> IFuaranLiveChannel).Close()
            registry.Detach(connId, stream)
            releaseSlot ()
    }
    :> Task

/// Phase 3119 / 3190 — the result of opening a connection for a request whose
/// transport checks passed. Called before anything is written to the response.
type private OpenOutcome =
    | Aborted
    | Refused of LiveOpenRefusal
    | Faulted
    | Opened of LiveHostConnection * (int -> unit)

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
        logger.LogError(ex, "Fuaran live connection factory failed on conn {ConnId}", connId)
    | None -> eprintfn "[Fuaran] live connection factory failed on conn %s: %s" connId ex.Message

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
    (config: LiveAppConfig<'Model, 'Msg>)
    (ctx: HttpContext)
    (request: LiveConnectionRequest)
    (made: LiveSession<'Model, 'Msg>)
    (outbox: EffectOutbox<'Msg> option)
    : Result<LiveHostConnection * (int -> unit), LiveOpenRefusal> =
    let connId = request.Key

    // Phase 212 — denials are recorded by default. Compose a logging sink onto
    // the session's `OnReject` seam so a G1 rejection reaches the host's logger
    // (via `RejectReason.describe` — log-safe, no payload values) even when the
    // host wired nothing; the host's own sink (if any) still fires. Falls back
    // to stderr when no `ILoggerFactory` is registered (mirrors the WebSocket
    // backend's parse-failure posture).
    let logReject =
        match ctx.RequestServices.GetService typeof<ILoggerFactory> with
        | :? ILoggerFactory as lf ->
            let logger = lf.CreateLogger "Fuaran.UI.ServerDriven"

            fun (reason: RejectReason) ->
                logger.LogWarning(
                    "Fuaran live event rejected on conn {ConnId}: {Reason}",
                    connId,
                    RejectReason.describe reason
                )
        | _ ->
            fun reason -> eprintfn "[Fuaran] live event rejected on conn %s: %s" connId (RejectReason.describe reason)

    // Phase 2170 — an awaited effect that faults is reported, never lost.
    let logEffectFault =
        match ctx.RequestServices.GetService typeof<ILoggerFactory> with
        | :? ILoggerFactory as lf ->
            let logger = lf.CreateLogger "Fuaran.UI.ServerDriven"

            fun (ex: exn) -> logger.LogError(ex, "Fuaran live effect failed on conn {ConnId}", connId)
        | _ -> fun ex -> eprintfn "[Fuaran] live effect failed on conn %s: %s" connId ex.Message

    let session =
        let hostOnReject = made.Services.OnReject

        { made with
            Services =
                { made.Services with
                    OnReject =
                        fun reason ->
                            logReject reason
                            hostOnReject reason } }

    let remotePrincipal = RemoteSession.principalOf request.Principal

    match
        RemoteSession.Open(
            connId,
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
        | Some effects -> conn.EnableEffects(effects, logEffectFault, request.Lifetime)
        | None -> ()

        // Host opt-in seams (form validation / routing / durability / telemetry),
        // applied before the session sees its first event.
        config.ConfigureConnection request.Principal conn
        conn.Start()

        // A client that reports a last-applied sequence is reconnecting, but not to
        // this connection: its DOM belongs to a session this one is not. Re-baseline
        // it on this session rather than patch a DOM the server does not describe —
        // unless the host already pushed a restored frame (`ResumeFrom`).
        if request.LastSeq.IsSome && conn.Frame = 1L then
            conn.Reattach(-1, ignore)

        Ok(conn.ToHostConnection(), (fun lastSeq -> conn.Reattach(lastSeq, ignore)))

/// The opener of the session-taking maps: admit the connection's principal on
/// `config.Channel` first, await `openSession`, then open the `RemoteSession`.
let private sessionOpener
    (config: LiveAppConfig<'Model, 'Msg>)
    (openSession: CancellationToken -> Task<(LiveSession<'Model, 'Msg> * EffectOutbox<'Msg> option) option>)
    : Opener =
    fun ctx request ->
        task {
            match RemoteSession.principalOf request.Principal, config.Channel.Anonymous with
            | None, None -> return Refused(RemoteSession.toOpenRefusal Fuaran.MVU.Remote.Refusal.Anonymous)
            | _ ->
                match! openSession ctx.RequestAborted with
                | None -> return Aborted
                | Some(made, outbox) ->
                    match connectSession config ctx request made outbox with
                    | Ok opened -> return Opened opened
                    | Error refusal -> return Refused refusal
        }

/// Phase 3190 — the opener of `mapFuaranLiveHostedWithRefusal`: await the
/// host's refusing factory. A resync replays through the host's own re-attach,
/// on the stream attached.
let private hostOpenerWithRefusal (connect: LiveHostConnectionOpener) : Opener =
    fun ctx request ->
        task {
            match! LiveHostConnection.tryStart ctx.RequestAborted connect request with
            | None -> return Aborted
            | Some(Error refusal) -> return Refused refusal
            | Some(Ok conn) -> return Opened(conn, (fun lastSeq -> conn.Reattach lastSeq ignore))
        }

/// Phase 3119 — the opener of `mapFuaranLiveHosted`: await the host's factory.
let private hostOpener (connect: LiveHostConnectionFactory) : Opener =
    hostOpenerWithRefusal (fun req ->
        async {
            let! conn = connect req
            return Ok conn
        })

/// One live SSE stream over a freshly opened connection: bind the cookie,
/// register the connection with this stream attached, and drain.
let private serveStream
    (config: LiveAppConfig<'Model, 'Msg>)
    (registry: ConnectionRegistry)
    (activity: ConcurrentDictionary<string, ActivityEntry>)
    (ctx: HttpContext)
    (request: LiveConnectionRequest)
    (boundTo: string)
    (relay: RelayChannel<SseChannel>)
    (registerHandle: ILiveConnection -> obj -> unit)
    (releaseSlot: unit -> unit)
    (conn: LiveHostConnection, resync: int -> unit)
    : Task =
    streamHeaders ctx
    // The signed token is the session-routing authz credential (the POST
    // handler reads it back from this cookie and verifies it to route inbound
    // events). Harden the cookie transport too: HttpOnly (no script access),
    // Secure (HTTPS only), SameSite=Strict (no cross-site send) so it cannot
    // be lifted by injected script or replayed cross-origin.
    ctx.Response.Cookies.Append(
        config.CookieName,
        ConnToken.sign config.Secret request.Principal boundTo,
        CookieOptions(HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict)
    )

    // The queue THIS stream drains, taken before the connection is registered:
    // a reconnect that re-attaches later swaps in its own queue and closes this
    // one, which ends this stream rather than sharing it.
    let channel = relay.Current
    let stream = obj ()
    registerHandle (toReattachableHandle conn resync relay) stream
    drain config ctx registry activity request.Key stream channel releaseSlot

/// Re-attach `stream` to `conn` and hand back the queue it drains; if
/// catching the client up throws, the stream detaches again before the failure
/// propagates. (Outside the handler's `task`, so its state machine stays
/// statically compilable.)
let private reattachOrDetach
    (registry: ConnectionRegistry)
    (connId: string)
    (stream: obj)
    (conn: IReattachable)
    (lastSeq: int)
    : SseChannel =
    try
        conn.Reattach lastSeq
    with _ ->
        registry.Detach(connId, stream)
        reraise ()

let private serveReattached
    (config: LiveAppConfig<'Model, 'Msg>)
    (registry: ConnectionRegistry)
    (activity: ConcurrentDictionary<string, ActivityEntry>)
    (ctx: HttpContext)
    (connId: string)
    (stream: obj)
    (conn: IReattachable)
    (lastSeq: int)
    (releaseSlot: unit -> unit)
    : Task =
    task {
        try
            streamHeaders ctx
            let channel = reattachOrDetach registry connId stream conn lastSeq
            do! drain config ctx registry activity connId stream channel releaseSlot
        finally
            releaseSlot ()
    }
    :> Task

/// A stream that opens a connection: the first visit, or a reconnect that could
/// not re-attach.
let private openFresh
    (config: LiveAppConfig<'Model, 'Msg>)
    (opener: Opener)
    (registry: ConnectionRegistry)
    (activity: ConcurrentDictionary<string, ActivityEntry>)
    (ctx: HttpContext)
    (principal: string)
    (cookieId: string option)
    (tab: string option)
    (lastSeq: int option)
    (releaseSlot: unit -> unit)
    : Task =
    // Bind the id to the request principal (Phase 211): the cookie value is the
    // HMAC-signed token, not a bare GUID, so the POST handler can reject a
    // forged / cross-principal id rather than routing it. A tabless stream
    // mints a fresh id per connection (one stream per browser: the last one
    // opened routes the POSTs); a stream naming its tab keeps the id the cookie
    // already carries (Phase 1928), so the tabs of one browser share one
    // principal-bound id and are told apart by their tab.
    let boundTo =
        match tab, cookieId with
        | Some _, Some id -> id
        | _ -> Guid.NewGuid().ToString("N")

    let key = LiveReconnect.connectionKey boundTo tab
    let queueCapacity = max 1 config.Limits.OutboundQueueCapacity
    let relay = RelayChannel(fun () -> SseChannel(capacity = queueCapacity))
    let lifetime = new CancellationTokenSource()
    let mutable evicted = 0
    let mutable hostClosed = 0
    let mutable registeredHandle: ILiveConnection option = None

    let evict () =
        if Interlocked.Exchange(&evicted, 1) = 0 then
            (relay :> IFuaranLiveChannel).Close()
            lifetime.Cancel()

    let isHostClosed () = Volatile.Read(&hostClosed) <> 0

    let registerHandle (handle: ILiveConnection) (stream: obj) =
        if not (isHostClosed ()) then
            Volatile.Write(&registeredHandle, Some handle)
            registry.AddAttached(key, handle, stream, evict)

            if isHostClosed () then
                match registry.TryGet key with
                | Some current when obj.ReferenceEquals(current, handle) -> registry.Remove key
                | _ -> ()

                evict ()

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
            // Phase 2170 / 3190 — the connection is opened FIRST, before
            // anything is written to the response, so a factory that never
            // answers, declines with a `LiveOpenRefusal`, or throws leaves no
            // half-open stream, no cookie, and nothing registered.
            match! runOpener opener ctx request with
            | Aborted -> evict () // the client went away before its connection existed
            | Refused refusal ->
                evict ()
                ctx.Response.StatusCode <- LiveOpenRefusal.statusCode refusal
            | Faulted ->
                evict ()

                if not ctx.Response.HasStarted then
                    ctx.Response.StatusCode <- 500
            | Opened(conn, resync) ->
                do!
                    serveStream
                        config
                        registry
                        activity
                        ctx
                        request
                        boundTo
                        relay
                        registerHandle
                        releaseSlot
                        (conn, resync)
        finally
            releaseSlot ()
    }
    :> Task

let private streamHandler
    (config: LiveAppConfig<'Model, 'Msg>)
    (opener: Opener)
    (registry: ConnectionRegistry)
    (limiter: LiveConnectionLimiter)
    (activity: ConcurrentDictionary<string, ActivityEntry>)
    (ctx: HttpContext)
    : Task =
    match tryTab ctx with
    | Error() ->
        ctx.Response.StatusCode <- 400 // Bad Request — malformed tab id
        Task.CompletedTask
    | Ok tab ->
        let principal = config.ResolvePrincipal ctx

        match limiter.TryAcquire(clientAddress ctx, principal) with
        | None ->
            ctx.Response.StatusCode <- 429 // Too Many Requests — global, per-address or per-principal cap reached
            Task.CompletedTask
        | Some releaseSlot ->
            let cookieId = boundId config principal ctx
            let lastSeq = lastEventId ctx
            let stream = obj ()

            // Phase 1928 — a reconnect re-attaches to the session the client had:
            // `Last-Event-ID` present, the cookie re-verified against THIS request's
            // principal, and that id (scoped by the tab) registered. No session is
            // opened for it: the client's own is still here.
            let reattach =
                match cookieId, lastSeq with
                | Some id, Some last ->
                    let connId = LiveReconnect.connectionKey id tab

                    registry.TryReattach(connId, stream, tab.IsSome)
                    |> Option.map (fun conn -> connId, conn, last)
                | _ -> None

            match reattach with
            | Some(connId, conn, last) ->
                serveReattached config registry activity ctx connId stream conn last releaseSlot
            | None -> openFresh config opener registry activity ctx principal cookieId tab lastSeq releaseSlot

/// Hand `ev` to a registered connection; whether it took it. A connection a
/// host registered by hand (`ConnectionRegistry.Add`) has no say, and takes it.
let private admit (conn: ILiveConnection) (ev: LiveEvent) : LiveAdmission =
    match conn with
    | :? IReattachable as opened -> opened.Admit ev
    | other ->
        other.Handle ev
        LiveAdmission.Accepted

/// Read `stream` up to `maxBytes` using pooled byte buffers (Phase 3036).
/// Returns `Error ()` immediately when the stream exceeds `maxBytes` — closing
/// the chunked / length-less request bypass without buffering past the cap.
let private readBoundedBodyAsync
    (stream: Stream)
    (maxBytes: int64)
    (ct: CancellationToken)
    : Task<Result<string, unit>> =
    if maxBytes < 0L then
        Task.FromResult(Error())
    else
        task {
            let chunk = ArrayPool<byte>.Shared.Rent 8192
            let mutable acc: byte[] option = None
            let mutable total = 0
            let mutable overCap = false
            let mutable eof = false
            let maxIntCap = int (min (int64 (Int32.MaxValue - 64)) maxBytes)

            try
                while not eof && not overCap do
                    let! read = stream.ReadAsync(Memory<byte>(chunk, 0, chunk.Length), ct)

                    if read = 0 then
                        eof <- true
                    elif int64 total + int64 read > maxBytes || total + read > maxIntCap then
                        overCap <- true
                    else
                        let needed = total + read

                        let target =
                            match acc with
                            | Some existing when existing.Length >= needed -> existing
                            | Some existing ->
                                let nextCap = min maxIntCap (max needed (existing.Length * 2))
                                let grown = ArrayPool<byte>.Shared.Rent nextCap
                                Buffer.BlockCopy(existing, 0, grown, 0, total)
                                ArrayPool<byte>.Shared.Return(existing, false)
                                acc <- Some grown
                                grown
                            | None ->
                                let initCap = min maxIntCap (max needed 4096)
                                let fresh = ArrayPool<byte>.Shared.Rent initCap
                                acc <- Some fresh
                                fresh

                        Buffer.BlockCopy(chunk, 0, target, total, read)
                        total <- needed

                if overCap then
                    return Error()
                else
                    let text =
                        match acc with
                        | None -> ""
                        | Some buf -> Encoding.UTF8.GetString(buf, 0, total)

                    return Ok text
            finally
                ArrayPool<byte>.Shared.Return(chunk, false)

                match acc with
                | Some buf -> ArrayPool<byte>.Shared.Return(buf, false)
                | None -> ()
        }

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

let private reportOriginRefusal (config: LiveAppConfig<'Model, 'Msg>) (ctx: HttpContext) (reason: OriginRefusal) =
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
        logger.LogWarning("Fuaran live SSE event rejected: {Reason}", OriginRefusal.describe reason)
    | None -> eprintfn "[Fuaran] live SSE event rejected: %s" (OriginRefusal.describe reason)

    config.OnOriginRejected reason

let private checkOrigin (config: LiveAppConfig<'Model, 'Msg>) (ctx: HttpContext) : bool =
    let policy: OriginPolicy =
        { AllowedOrigins = config.AllowedOrigins
          AllowNonBrowserCallers = config.AllowNonBrowserCallers }

    match OriginCheck.check policy (originRequestOf ctx) with
    | Ok() -> true
    | Error reason ->
        reportOriginRefusal config ctx reason
        false

let private eventHandler
    (config: LiveAppConfig<'Model, 'Msg>)
    (registry: ConnectionRegistry)
    (activity: ConcurrentDictionary<string, ActivityEntry>)
    (ctx: HttpContext)
    : Task =
    // Phase 3356 — enforce the shared origin check before authenticating
    // the cookie, reading the body or touching any live connection.
    if not (checkOrigin config ctx) then
        ctx.Response.StatusCode <- 403 // Forbidden — cross-origin or unproven-origin event POST refused
        Task.CompletedTask
    else
        task {
            // Verify the signed connId token against the request principal (Phase 211,
            // C1): a missing / forged / cross-principal cookie yields no connId and is
            // rejected 401, never routed. The registry lookup is no longer the entire
            // gate — the cryptographic binding is. The event routes to the stream of
            // the tab that sent it (Phase 1928): the cookie binds the principal, the
            // tab id selects the connection.
            let principal = config.ResolvePrincipal ctx

            match boundId config principal ctx, tryTab ctx with
            | None, _ -> ctx.Response.StatusCode <- 401 // Unauthorized — unbound / forged connId
            | Some _, Error() -> ctx.Response.StatusCode <- 400 // Bad Request — malformed tab id
            | Some id, Ok tab ->
                let connId = LiveReconnect.connectionKey id tab
                // Phase 3036 — enforce `MaxBodyBytes` both pre-read (when `Content-Length`
                // is advertised) AND during streaming (closing chunked / HTTP/2 bodies
                // that omit or under-declare `Content-Length`).
                let maxBodyBytes = config.MaxBodyBytes

                match ctx.Request.ContentLength |> Option.ofNullable with
                | Some len when len > maxBodyBytes || len < 0L -> ctx.Response.StatusCode <- 413 // Payload Too Large
                | _ ->
                    match! readBoundedBodyAsync ctx.Request.Body maxBodyBytes ctx.RequestAborted with
                    | Error() -> ctx.Response.StatusCode <- 413 // Payload Too Large
                    | Ok body ->
                        // Guarded parse (Phase 211, C2/M1): a malformed body is a clean 400,
                        // never an unhandled exception; both transports share this seam.
                        match Inbound.tryParseLiveEvent connId body with
                        | None -> ctx.Response.StatusCode <- 400 // Bad Request — malformed body
                        | Some ev ->
                            // Phase 3119 / 3190 — route to the registered connection
                            // (`204` accepted, `429` refused); a verified token whose
                            // connection is no longer registered is answered `410 Gone`.
                            ctx.Response.StatusCode <-
                                match registry.TryGet connId with
                                | Some conn ->
                                    match activity.TryGetValue connId with
                                    | true, entry -> entry.Touch()
                                    | false, _ -> ()

                                    match admit conn ev with
                                    | LiveAdmission.Accepted -> 204
                                    | LiveAdmission.Refused -> 429 // Too Many Requests
                                | None -> 410 // Gone — verified token, but connection is not registered
        }
        :> Task

/// The two endpoints every map shares, over `opener`.
let private mapWith (app: IEndpointRouteBuilder) (config: LiveAppConfig<'Model, 'Msg>) (opener: Opener) =
    let registry = ConnectionRegistry()
    let limiter = LiveConnectionLimiter config.Limits
    let activity = ConcurrentDictionary<string, ActivityEntry>(StringComparer.Ordinal)

    app.MapGet(config.StreamPath, RequestDelegate(streamHandler config opener registry limiter activity))
    |> ignore

    app.MapPost(config.EventPath, RequestDelegate(eventHandler config registry activity))
    |> ignore

    registry

/// Map the Fuaran live endpoints onto an `IEndpointRouteBuilder`. Returns the
/// `ConnectionRegistry` (for the host to inspect live-connection count / close).
let mapFuaranLive (app: IEndpointRouteBuilder) (config: LiveAppConfig<'Model, 'Msg>) : ConnectionRegistry =
    mapWith app config (sessionOpener config (fun _ -> Task.FromResult(Some(config.MakeSession(), None))))

/// Phase 2170 — `mapFuaranLive` for a session factory that awaits. Identical
/// endpoints, token binding, reject sink and connection hook; the difference is
/// that the stream handler AWAITS `makeSession` before the connection exists,
/// without blocking a thread, so a host whose session state lives behind an
/// async store reads it in the factory rather than ahead of the request. When
/// the factory returns an `EffectOutbox` (a session built by
/// `Driver.initWithEffects`), the connection runs the update's awaited effects
/// in order, bound to the request's lifetime, with faults logged. A factory that
/// never answers holds only its own request. `config.MakeSession` is not called
/// (`defaultAsyncConfig` builds a config for this map).
let mapFuaranLiveAsync
    (app: IEndpointRouteBuilder)
    (config: LiveAppConfig<'Model, 'Msg>)
    (makeSession: AsyncSessionFactory<'Model, 'Msg>)
    : ConnectionRegistry =
    mapWith app config (sessionOpener config (fun aborted -> AsyncSessionFactory.start aborted makeSession))

/// Phase 3119 — `mapFuaranLive` for a host that supplies the connection itself
/// (a host that runs its own loop). Identical endpoints, token binding, tab
/// binding, body cap, guarded parse and reconnect: the stream handler awaits
/// `connect` with the resolved principal, the connection key, the channel to
/// push through, the client's reported sequence and the connection's lifetime,
/// before anything is written to the response; a factory that never answers
/// ends with its request. Every event that passes the checks reaches the
/// connection's `Handle`; a `Refused` answer is told to the client as `429`.
/// A stream that re-attaches within the reconnect grace reaches its `Reattach`.
/// `config.MakeSession` and `config.ConfigureConnection` are not called
/// (`defaultAsyncConfig` builds a config for this map).
let mapFuaranLiveHosted
    (app: IEndpointRouteBuilder)
    (config: LiveAppConfig<'Model, 'Msg>)
    (connect: LiveHostConnectionFactory)
    : ConnectionRegistry =
    mapWith app config (hostOpener connect)

/// Phase 3190 — `mapFuaranLiveHosted` for a host that may decline to open a
/// connection with one of the closed `LiveOpenRefusal` reasons instead of
/// throwing. On refusal the transport answers `401`, `403`, `404` or `503`
/// before writing stream headers or setting a cookie, writes an empty body,
/// releases the limiter slot, and registers nothing. Additive beside
/// `mapFuaranLiveHosted`.
let mapFuaranLiveHostedWithRefusal
    (app: IEndpointRouteBuilder)
    (config: LiveAppConfig<'Model, 'Msg>)
    (connect: LiveHostConnectionOpener)
    : ConnectionRegistry =
    mapWith app config (hostOpenerWithRefusal connect)
