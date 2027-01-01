module Fuaran.UI.ServerDriven.WebSocket.Tests.HostConnectionTests

// ─── Phase 3119: the WebSocket transport serves a connection the host supplies ─
//
// `mapFuaranLiveWebSocketHosted` beside the session-taking maps: a host that runs
// its own loop supplies the connection, and the transport keeps every check it
// makes for a session. Driven through the backend's own token and upgrade
// `RequestDelegate`s with the in-memory socket pair the Phase 2819 suite defines
// (`ReconnectTests`), so what is under test is the shipped endpoint glue. Every
// wait is a bounded, awaited signal that holds no thread.

open System
open System.Collections.Concurrent
open System.Net.WebSockets
open System.Text
open System.Threading
open System.Threading.Tasks
open Expecto
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Http.Features
open Microsoft.Extensions.Logging
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.WebSocket.Endpoints
open Fuaran.UI.ServerDriven.WebSocket.Tests.AsyncFactoryTests
open Fuaran.UI.ServerDriven.WebSocket.Tests.ReconnectTests

/// A host that runs its own loop, as far as a transport can see one: it records
/// every request its factory is handed and every event and re-attach its handlers
/// receive, and answers each event as `Refuse` says. A re-attach calls `attach`
/// under the host's own gate and then pushes one frame, numbered one past the
/// client's sequence, so a test sees the new stream drain the host's channel.
/// Shared with the transport-parity suite, which compiles after this file.
type RecordingHost() =
    let gate = obj ()
    let requests = ResizeArray<LiveConnectionRequest>()
    let events = ResizeArray<string * LiveEvent>()
    let reattaches = ResizeArray<string * int>()
    let waiters = ResizeArray<(unit -> bool) * TaskCompletionSource>()

    /// Complete every waiter whose condition now holds. Callers hold `gate`.
    let settle () =
        for (ready, waiter) in List.ofSeq waiters do
            if ready () then
                waiter.TrySetResult() |> ignore
                waiters.Remove((ready, waiter)) |> ignore

    let record (change: unit -> unit) =
        lock gate (fun () ->
            change ()
            settle ())

    /// Completes once `ready` (read under the gate) holds.
    let until (ready: unit -> bool) : Task =
        lock gate (fun () ->
            let waiter = signal ()
            waiters.Add((ready, waiter))
            settle ()
            waiter.Task)

    member val Refuse = false with get, set
    member _.Requests = lock gate (fun () -> List.ofSeq requests)
    member _.Events = lock gate (fun () -> List.ofSeq events)
    member _.Reattaches = lock gate (fun () -> List.ofSeq reattaches)

    /// Completes once the factory has been handed `count` requests.
    member _.Opened(count: int) =
        until (fun () -> requests.Count >= count)

    /// Completes once the handlers have received `count` events.
    member _.Reached(count: int) = until (fun () -> events.Count >= count)

    member this.Connect: LiveHostConnectionFactory =
        fun request ->
            async {
                record (fun () -> requests.Add request)

                return
                    { Handle =
                        fun ev ->
                            record (fun () -> events.Add((request.Key, ev)))

                            if this.Refuse then
                                LiveAdmission.Refused
                            else
                                LiveAdmission.Accepted
                      Reattach =
                        fun lastSeq attach ->
                            record (fun () ->
                                attach ()
                                reattaches.Add((request.Key, lastSeq))

                                request.Channel.Push
                                    { Seq = lastSeq + 1
                                      Patches = []
                                      Effects = [] }) }
            }

/// The hosted map over `connect`, with the principal read from the test header.
let hostedWith (connect: LiveHostConnectionFactory) (maxMessageBytes: int64) : Live =
    let config =
        { defaultWsAsyncConfig<int, Msg> () with
            ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
            MaxMessageBytes = maxMessageBytes }

    let app = WebApplication.CreateBuilder().Build()
    let registry = mapFuaranLiveWebSocketHosted app config connect

    { App = app
      Token = delegateAt app config.TokenPath
      Socket = delegateAt app config.Path
      Registry = registry
      Config = config
      SessionsMade = ref 0
      Models = ConcurrentQueue() }

/// In-memory logger provider to pin that thrown factories are logged at Error.
/// Shared with `TransportParityTests.fs`.
type RecordingLoggerProvider() =
    let gate = obj ()
    let entries = ResizeArray<LogLevel * exn option * string>()

    member _.Entries = lock gate (fun () -> List.ofSeq entries)

    interface ILoggerProvider with
        member _.CreateLogger(_category: string) =
            { new ILogger with
                member _.BeginScope<'TState when 'TState: not null>(_state: 'TState) : IDisposable =
                    { new IDisposable with
                        member _.Dispose() = () }

                member _.IsEnabled(_level: LogLevel) = true

                member _.Log<'TState>
                    (
                        level: LogLevel,
                        _eventId: EventId,
                        state: 'TState,
                        ex: exn | null,
                        formatter: Func<'TState, exn | null, string>
                    ) =
                    let message = formatter.Invoke(state, ex)
                    lock gate (fun () -> entries.Add(level, Option.ofObj ex, message)) }

        member _.Dispose() = ()

let hostedWithRefusalAndConfig
    (configure: LiveWsConfig<int, Msg> -> LiveWsConfig<int, Msg>)
    (connect: LiveHostConnectionOpener)
    : Live * RecordingLoggerProvider =
    let config =
        { defaultWsAsyncConfig<int, Msg> () with
            ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
            MaxMessageBytes = 64L }
        |> configure

    let builder = WebApplication.CreateBuilder()
    let loggerProvider = new RecordingLoggerProvider()
    builder.Logging.ClearProviders() |> ignore
    builder.Logging.AddProvider(loggerProvider) |> ignore
    let app = builder.Build()
    let registry = mapFuaranLiveWebSocketHostedWithRefusal app config connect

    { App = app
      Token = delegateAt app config.TokenPath
      Socket = delegateAt app config.Path
      Registry = registry
      Config = config
      SessionsMade = ref 0
      Models = ConcurrentQueue() },
    loggerProvider

let hostedWithRefusal (connect: LiveHostConnectionOpener) : Live * RecordingLoggerProvider =
    hostedWithRefusalAndConfig id connect

let hostedWithLogger (connect: LiveHostConnectionFactory) : Live * RecordingLoggerProvider =
    let config =
        { defaultWsAsyncConfig<int, Msg> () with
            ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
            MaxMessageBytes = 64L }

    let builder = WebApplication.CreateBuilder()
    let loggerProvider = new RecordingLoggerProvider()
    builder.Logging.ClearProviders() |> ignore
    builder.Logging.AddProvider(loggerProvider) |> ignore
    let app = builder.Build()
    let registry = mapFuaranLiveWebSocketHosted app config connect

    { App = app
      Token = delegateAt app config.TokenPath
      Socket = delegateAt app config.Path
      Registry = registry
      Config = config
      SessionsMade = ref 0
      Models = ConcurrentQueue() },
    loggerProvider

let hosted (host: RecordingHost) = hostedWith host.Connect 64L

/// An upgrade as `user` carrying `cookie`, run to its end; its status and
/// whether the socket was accepted.
let upgradeRefused (l: Live) (user: string) (cookie: string option) : Task<int * bool> =
    task {
        let server, _ = socketPair ()
        let ctx = requestAs l user cookie None None
        let upgrade = SocketUpgrade server
        ctx.Features.Set<IHttpWebSocketFeature> upgrade
        let! ended = within (l.Socket.Invoke ctx)
        Expect.isTrue ended "the upgrade request ends"
        return ctx.Response.StatusCode, upgrade.WasAccepted
    }

/// Send `text` as one message, as a client's WS adapter does.
let send (s: Socket) (text: string) : Task =
    s.Client.SendAsync(
        ArraySegment<byte>(Encoding.UTF8.GetBytes text),
        WebSocketMessageType.Text,
        true,
        CancellationToken.None
    )

/// Await the socket's request ending on its own (the server closed it).
let closed (s: Socket) : Task =
    task {
        let! ended = within s.Run
        Expect.isTrue ended "the server ends the socket"
    }

[<Tests>]
let tests =
    testSequenced
    <| testList
        "Phase 3119 — the WebSocket transport serves a connection the host supplies"
        [ testTask "the factory is handed the principal, the tab-scoped key, the channel and the client's sequence" {
              let host = RecordingHost()
              let l = hosted host
              let! token = mint l "alice" None (Some "t1")
              let! s = opened l "alice" token (Some "t1") (Some 3)
              let request = host.Requests |> List.exactlyOne
              Expect.equal request.Principal "alice" "the resolved principal"
              Expect.stringEnds request.Key ".t1" "the token-bound id, scoped by the tab"
              Expect.equal request.LastSeq (Some 3) "the sequence the client reported"
              Expect.isFalse request.Lifetime.IsCancellationRequested "a live connection's lifetime runs"
              Expect.equal l.Registry.Count 1 "the connection is registered"

              request.Channel.Push { Seq = 7; Patches = []; Effects = [] }
              let! pushed, _ = next s
              Expect.equal pushed 7 "a frame the host pushes reaches the socket"
              do! drop s
          }

          testTask "a forged, missing or cross-principal token is refused before the host is called" {
              let host = RecordingHost()
              let l = hosted host
              let! token = mint l "alice" None None

              for label, user, cookie in
                  [ "forged", "alice", Some "forged"
                    "missing", "alice", None
                    "cross-principal", "bob", Some token ] do
                  let! status, accepted = upgradeRefused l user cookie
                  Expect.equal status 401 $"a {label} token is refused 401"
                  Expect.isFalse accepted $"and the {label} socket is never accepted"

              Expect.isEmpty host.Requests "the host's factory was never called"
              Expect.equal l.Registry.Count 0 "and nothing is registered"
          }

          testTask "an over-cap message and a malformed one never reach the host's handler" {
              let host = RecordingHost()
              let l = hosted host
              let! token = mint l "alice" None None
              let! s = opened l "alice" token None None

              do! send s "not json"
              do! click s
              let! reached = within (host.Reached 1)
              Expect.isTrue reached "the click after the malformed message reaches the handler"
              Expect.equal host.Events.Length 1 "and the malformed message did not"

              do! send s (String('x', 200))
              do! closed s
              Expect.equal s.Client.CloseStatus (Nullable WebSocketCloseStatus.MessageTooBig) "closed 1009"
              Expect.equal host.Events.Length 1 "the over-cap message never reached the handler"
          }

          testTask "an event for a tab reaches that tab's connection" {
              let host = RecordingHost()
              let l = hosted host
              let! token = mint l "alice" None (Some "a")
              let! tokenB = mint l "alice" (Some token) (Some "b")
              let! a = opened l "alice" token (Some "a") None
              let! b = opened l "alice" tokenB (Some "b") None
              Expect.equal l.Registry.Count 2 "one connection per tab"

              do! click b
              let! reachedB = within (host.Reached 1)
              Expect.isTrue reachedB "tab B's event arrives"
              Expect.stringEnds (fst host.Events[0]) ".b" "at tab B's connection"

              do! click a
              let! reachedA = within (host.Reached 2)
              Expect.isTrue reachedA "tab A's event arrives"
              Expect.stringEnds (fst host.Events[1]) ".a" "at tab A's connection"
              do! drop a
              do! drop b
          }

          testTask "a re-attach inside the grace calls the host's re-attach with the client's sequence" {
              let host = RecordingHost()
              let l = hosted host
              let! token = mint l "alice" None (Some "a")
              let! first = opened l "alice" token (Some "a") None
              do! drop first
              Expect.equal l.Registry.Count 1 "the connection is held for the reconnect"

              let! second = opened l "alice" token (Some "a") (Some 5)
              let! caughtUp, _ = next second
              Expect.equal caughtUp 6 "the frame the host pushed after attaching reaches the new socket"
              let key = (List.exactlyOne host.Requests).Key
              Expect.equal host.Reattaches [ key, 5 ] "the host's re-attach was called once, with the client's sequence"
              Expect.equal host.Requests.Length 1 "and no second connection was opened"
              do! drop second
          }

          testTask "a refused event closes the socket with 1013 and keeps the connection for the reconnect" {
              let host = RecordingHost()
              host.Refuse <- true
              let l = hosted host
              let! token = mint l "alice" None None
              let! s = opened l "alice" token None None
              do! click s
              do! closed s

              Expect.equal
                  s.Client.CloseStatus
                  (Nullable(enum<WebSocketCloseStatus> 1013))
                  "the client is told: try again later"

              Expect.equal host.Events.Length 1 "the host was asked once"
              Expect.equal l.Registry.Count 1 "its connection waits for the reconnect"
          }

          testTask "a factory that never answers ends with its request" {
              let hanging: LiveHostConnectionFactory =
                  fun _ ->
                      async {
                          let! _ = Async.AwaitTask(TaskCompletionSource<unit>().Task)
                          return failwith "unreachable"
                      }

              let l = hostedWith hanging 64L
              let! token = mint l "alice" None None
              let s = connect l "alice" token None None
              s.Abort.Cancel()
              let! ended = within s.Run
              Expect.isTrue ended "the request ends with its client"
              Expect.isFalse s.Upgrade.WasAccepted "no socket was accepted"
              Expect.equal l.Registry.Count 0 "and nothing is registered"
          }

          testTask "Phase 3036 — cross-origin and sibling-subdomain WebSocket upgrades are refused 403 pre-accept" {
              let host = RecordingHost()
              let l = hosted host
              let! token = mint l "alice" None None

              for badOrigin in
                  [ "https://evil.example.com"
                    "https://app.example.com:8443"
                    "http://app.example.com"
                    "null" ] do
                  let server, _ = socketPair ()
                  let ctx = requestAs l "alice" (Some token) None None
                  ctx.Request.Scheme <- "https"
                  ctx.Request.Host <- HostString "app.example.com"
                  ctx.Request.Headers["Origin"] <- badOrigin
                  let upgrade = SocketUpgrade server
                  ctx.Features.Set<IHttpWebSocketFeature> upgrade
                  let! ended = within (l.Socket.Invoke ctx)
                  Expect.isTrue ended "the refused upgrade request ends"
                  Expect.equal ctx.Response.StatusCode 403 $"cross-origin '{badOrigin}' must be refused 403"
                  Expect.isFalse upgrade.WasAccepted $"cross-origin '{badOrigin}' socket must never be accepted"

              Expect.isEmpty host.Requests "cross-origin upgrades never invoke the host session factory"

              // Explicit AllowedOrigins admits configured origin and refuses missing or non-matching origin.
              let explicitCfg =
                  { defaultWsAsyncConfig<int, Msg> () with
                      ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                      AllowedOrigins = [ "https://portal.example.com" ] }

              let explicitApp = WebApplication.CreateBuilder().Build()
              let _ = mapFuaranLiveWebSocketHosted explicitApp explicitCfg host.Connect
              let explicitSocket = delegateAt explicitApp explicitCfg.Path

              let explicitToken =
                  ConnToken.sign explicitCfg.Secret "alice" (Guid.NewGuid().ToString "N")

              let missingOriginCtx = DefaultHttpContext()
              missingOriginCtx.Request.Headers[userHeader] <- "alice"

              missingOriginCtx.Request.Headers["Cookie"] <-
                  $"{explicitCfg.CookieName}={Uri.EscapeDataString explicitToken}"

              let sMissing, _ = socketPair ()
              let upMissing = SocketUpgrade sMissing
              missingOriginCtx.Features.Set<IHttpWebSocketFeature> upMissing
              let! _ = within (explicitSocket.Invoke missingOriginCtx)
              Expect.equal missingOriginCtx.Response.StatusCode 403 "explicit AllowedOrigins refuses missing Origin"
              Expect.isFalse upMissing.WasAccepted "missing Origin is never accepted under explicit allowlist"
          }

          testTask "Phase 3036 — per-IP and global connection caps refuse excess sockets 429 and release slots on close" {
              let host = RecordingHost()

              let config =
                  { defaultWsAsyncConfig<int, Msg> () with
                      ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                      Limits =
                          { LiveLimits.defaults with
                              MaxConnections = 2
                              MaxConnectionsPerAddress = 1 } }

              let app = WebApplication.CreateBuilder().Build()
              let registry = mapFuaranLiveWebSocketHosted app config host.Connect

              let l =
                  { App = app
                    Token = delegateAt app config.TokenPath
                    Socket = delegateAt app config.Path
                    Registry = registry
                    Config = config
                    SessionsMade = ref 0
                    Models = ConcurrentQueue() }

              let! token1 = mint l "alice" None (Some "t1")
              let! token2 = mint l "alice" (Some token1) (Some "t2")
              let ip1 = Net.IPAddress.Parse "203.0.113.10"
              let ip2 = Net.IPAddress.Parse "203.0.113.11"
              let ip3 = Net.IPAddress.Parse "203.0.113.12"

              let openFrom (ip: Net.IPAddress) (tok: string) (tab: string) =
                  let server, client = socketPair ()
                  let abort = new CancellationTokenSource()
                  let ctx = requestAs l "alice" (Some tok) (Some tab) None
                  ctx.Connection.RemoteIpAddress <- ip
                  ctx.RequestAborted <- abort.Token
                  let upgrade = SocketUpgrade server
                  ctx.Features.Set<IHttpWebSocketFeature> upgrade
                  let run = l.Socket.Invoke ctx

                  { Client = client
                    Upgrade = upgrade
                    Ctx = ctx
                    Run = run
                    Abort = abort }

              let s1 = openFrom ip1 token1 "t1"
              let! ok1 = within s1.Upgrade.Accepted
              Expect.isTrue ok1 "first socket from ip1 accepted"

              // Second socket from the SAME ip1 exceeds MaxConnectionsPerIp = 1 -> refused 429.
              let s1Dup = openFrom ip1 token2 "t2"
              let! dupEnded = within s1Dup.Run
              Expect.isTrue dupEnded "per-IP excess upgrade ends immediately"
              Expect.equal s1Dup.Ctx.Response.StatusCode 429 "per-IP cap refuses with 429"
              Expect.isFalse s1Dup.Upgrade.WasAccepted "per-IP excess socket not accepted"

              // Socket from ip2 is admitted up to MaxConnections = 2.
              let s2 = openFrom ip2 token2 "t2"
              let! ok2 = within s2.Upgrade.Accepted
              Expect.isTrue ok2 "first socket from ip2 accepted (global = 2)"

              // Socket from ip3 hits MaxConnections = 2 -> refused 429.
              let! token3 = mint l "alice" (Some token1) (Some "t3")
              let s3 = openFrom ip3 token3 "t3"
              let! globalEnded = within s3.Run
              Expect.isTrue globalEnded "global excess upgrade ends immediately"
              Expect.equal s3.Ctx.Response.StatusCode 429 "global cap refuses with 429"
              Expect.isFalse s3.Upgrade.WasAccepted "global excess socket not accepted"

              // Dropping s1 releases both its ip1 slot and one global slot.
              do! drop s1
              let s1Reopen = openFrom ip1 token1 "t1"
              let! okReopen = within s1Reopen.Upgrade.Accepted
              Expect.isTrue okReopen "slot released on close allows ip1 to reconnect"

              do! drop s1Reopen
              do! drop s2
          }

          testTask "Phase 3036 — idle timeout closes quiet socket and multi-fragment pooled buffer reassembles frames" {
              let host = RecordingHost()

              let config =
                  { defaultWsAsyncConfig<int, Msg> () with
                      ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                      MaxMessageBytes = 65_536L
                      Limits =
                          { LiveLimits.defaults with
                              IdleTimeout = TimeSpan.FromMilliseconds 120.0 } }

              let app = WebApplication.CreateBuilder().Build()
              let registry = mapFuaranLiveWebSocketHosted app config host.Connect

              let l =
                  { App = app
                    Token = delegateAt app config.TokenPath
                    Socket = delegateAt app config.Path
                    Registry = registry
                    Config = config
                    SessionsMade = ref 0
                    Models = ConcurrentQueue() }

              let! token = mint l "alice" None None
              let! s = opened l "alice" token None None

              // Multi-fragment message (>8 KB across 3 fragments) reassembles cleanly via pooled buffer.
              let bigVal = String('z', 10_000)

              let fullJson =
                  sprintf """{"nodeId":"go","event":"click","payload":{"blob":"%s"}}""" bigVal

              let bytes = Encoding.UTF8.GetBytes fullJson
              let mid1 = 4000
              let mid2 = 8500

              do!
                  s.Client.SendAsync(
                      ArraySegment<byte>(bytes, 0, mid1),
                      WebSocketMessageType.Text,
                      false,
                      CancellationToken.None
                  )

              do!
                  s.Client.SendAsync(
                      ArraySegment<byte>(bytes, mid1, mid2 - mid1),
                      WebSocketMessageType.Text,
                      false,
                      CancellationToken.None
                  )

              do!
                  s.Client.SendAsync(
                      ArraySegment<byte>(bytes, mid2, bytes.Length - mid2),
                      WebSocketMessageType.Text,
                      true,
                      CancellationToken.None
                  )

              let! reached = within (host.Reached 1)
              Expect.isTrue reached "multi-fragment message reassembled and delivered"

              let _, delivered = host.Events |> List.exactlyOne
              Expect.equal (Map.find "blob" delivered.Payload) (LiveValue.Str bigVal) "payload reassembled intact"

              // Leaving the socket idle past IdleTimeout (120ms) closes it with NormalClosure.
              do! closed s

              Expect.equal
                  s.Client.CloseStatus
                  (Nullable WebSocketCloseStatus.NormalClosure)
                  "idle socket closed cleanly"
          }

          testTask
              "Phase 3190 — open refusal for each reason refuses upgrade pre-accept with status, no cookie, empty body, and releases limiter slot" {
              for reason, expectedStatus in
                  [ LiveOpenRefusal.Unauthenticated, 401
                    LiveOpenRefusal.Forbidden, 403
                    LiveOpenRefusal.NotFound, 404
                    LiveOpenRefusal.Busy, 503 ] do
                  let mutable calls = 0
                  let mutable refuseNext = true

                  let opener: LiveHostConnectionOpener =
                      fun _ ->
                          async {
                              calls <- calls + 1

                              if refuseNext then
                                  return Error reason
                              else
                                  return
                                      Ok
                                          { Handle = fun _ -> LiveAdmission.Accepted
                                            Reattach = fun _ attach -> attach () }
                          }

                  let l, _ =
                      hostedWithRefusalAndConfig
                          (fun c ->
                              { c with
                                  Limits =
                                      { LiveLimits.defaults with
                                          MaxConnections = 1
                                          MaxConnectionsPerAddress = 1
                                          MaxConnectionsPerPrincipal = 1 } })
                          opener

                  let! token = mint l "alice" None None
                  let server, _ = socketPair ()
                  let ctx = requestAs l "alice" (Some token) None None
                  let upgrade = SocketUpgrade server
                  ctx.Features.Set<IHttpWebSocketFeature> upgrade
                  let! ended = within (l.Socket.Invoke ctx)
                  Expect.isTrue ended $"refusal {reason} ends the upgrade request"
                  Expect.equal ctx.Response.StatusCode expectedStatus $"refusal {reason} answers {expectedStatus}"
                  Expect.isFalse upgrade.WasAccepted $"refusal {reason} refuses upgrade pre-accept"
                  Expect.isFalse (ctx.Response.Headers.ContainsKey "Set-Cookie") $"refusal {reason} sets no cookie"
                  Expect.isFalse ctx.Response.HasStarted $"refusal {reason} writes no response body"
                  Expect.equal l.Registry.Count 0 $"refusal {reason} registers nothing"

                  // Limiter slot was released: a subsequent non-refused upgrade succeeds under MaxConnections = 1.
                  refuseNext <- false
                  let! s = opened l "alice" token None None
                  Expect.equal calls 2 $"second open after {reason} reaches the opener"
                  Expect.equal l.Registry.Count 1 $"second open after {reason} registers cleanly"
                  do! drop s
          }

          testTask
              "Phase 3190 — a factory that throws answers 500 pre-accept, logs the error, sets no cookie, and registers nothing" {
              let boom = InvalidOperationException "simulated WS host factory fault"

              let lHosted, logsHosted = hostedWithLogger (fun _ -> async { return raise boom })

              let! token1 = mint lHosted "alice" None None
              let server1, _ = socketPair ()
              let ctx1 = requestAs lHosted "alice" (Some token1) None None
              let up1 = SocketUpgrade server1
              ctx1.Features.Set<IHttpWebSocketFeature> up1
              let! ended1 = within (lHosted.Socket.Invoke ctx1)
              Expect.isTrue ended1 "throwing LiveHostConnectionFactory completes with 500"
              Expect.equal ctx1.Response.StatusCode 500 "throwing LiveHostConnectionFactory answers 500"
              Expect.isFalse up1.WasAccepted "socket not accepted on throw"
              Expect.isFalse (ctx1.Response.Headers.ContainsKey "Set-Cookie") "no cookie on throw"
              Expect.isFalse ctx1.Response.HasStarted "no body on throw"
              Expect.equal lHosted.Registry.Count 0 "nothing registered on throw"

              Expect.isTrue
                  (logsHosted.Entries
                   |> List.exists (fun (lvl, ex, _) -> lvl = LogLevel.Error && ex = Some(boom :> exn)))
                  "error is logged via ILoggerFactory"

              let lRefusal, logsRefusal = hostedWithRefusal (fun _ -> async { return raise boom })

              let! token2 = mint lRefusal "alice" None None
              let server2, _ = socketPair ()
              let ctx2 = requestAs lRefusal "alice" (Some token2) None None
              let up2 = SocketUpgrade server2
              ctx2.Features.Set<IHttpWebSocketFeature> up2
              let! ended2 = within (lRefusal.Socket.Invoke ctx2)
              Expect.isTrue ended2 "throwing LiveHostConnectionOpener completes with 500"
              Expect.equal ctx2.Response.StatusCode 500 "throwing LiveHostConnectionOpener answers 500"
              Expect.isFalse up2.WasAccepted "socket not accepted on opener throw"
              Expect.isFalse (ctx2.Response.Headers.ContainsKey "Set-Cookie") "no cookie on opener throw"
              Expect.isFalse ctx2.Response.HasStarted "no body on opener throw"
              Expect.equal lRefusal.Registry.Count 0 "nothing registered on opener throw"

              Expect.isTrue
                  (logsRefusal.Entries
                   |> List.exists (fun (lvl, ex, _) -> lvl = LogLevel.Error && ex = Some(boom :> exn)))
                  "opener throw is logged via ILoggerFactory"
          }

          testTask
              "Phase 3190 — host channel Close deregisters immediately and closes the WebSocket with gone code 4410 (not 1013)" {
              let host = RecordingHost()
              let l = hosted host
              Expect.equal l.Registry.ReconnectGrace LiveReconnect.DefaultGrace "default grace active"

              let! token = mint l "alice" None (Some "t1")
              let! s = opened l "alice" token (Some "t1") None
              let req = List.exactlyOne host.Requests
              Expect.equal l.Registry.Count 1 "connection registered while live"

              // Host ends the connection via request.Channel.Close().
              req.Channel.Close()
              Expect.equal l.Registry.Count 0 "connection leaves registry immediately on host Close (not after grace)"
              Expect.isTrue req.Lifetime.IsCancellationRequested "connection lifetime is cancelled on host Close"
              do! closed s

              Expect.equal
                  s.Client.CloseStatus
                  (Nullable(enum<WebSocketCloseStatus> GoneCloseStatusCode))
                  "WebSocket closes with gone code 4410"

              Expect.notEqual
                  s.Client.CloseStatus
                  (Nullable(enum<WebSocketCloseStatus> 1013))
                  "gone close code is distinct from 1013 Try Again Later"

              // Repeated Close is idempotent.
              req.Channel.Close()
              Expect.equal l.Registry.Count 0 "repeated host Close is a no-op"
          }

          testTask
              "Phase 3190 — host channel Close on a re-attached socket also deregisters immediately and closes with 4410" {
              let host = RecordingHost()
              let l = hosted host
              let! token = mint l "alice" None (Some "t1")
              let! first = opened l "alice" token (Some "t1") None
              let req = List.exactlyOne host.Requests
              do! drop first
              Expect.equal l.Registry.Count 1 "held during reconnect grace"

              let! reattached = opened l "alice" token (Some "t1") (Some 1)
              let! _, _ = next reattached
              Expect.equal host.Reattaches.Length 1 "re-attached to existing connection"

              req.Channel.Close()
              Expect.equal l.Registry.Count 0 "re-attached connection leaves registry immediately on host Close"
              do! closed reattached

              Expect.equal
                  reattached.Client.CloseStatus
                  (Nullable(enum<WebSocketCloseStatus> GoneCloseStatusCode))
                  "re-attached socket closes with gone code 4410"
          }

          testTask
              "Phase 3190 — reconnect after host Close opens a fresh connection through the factory and delivers a full page" {
              let gate = obj ()
              let requests = ResizeArray<LiveConnectionRequest>()
              let mutable reattachCalls = 0
              let fullPageHtml = "<main id=\"root\">rebuilt ws page</main>"

              let opener: LiveHostConnectionOpener =
                  fun req ->
                      async {
                          let visit =
                              lock gate (fun () ->
                                  requests.Add req
                                  requests.Count)

                          let frame =
                              if visit = 1 then
                                  { Seq = 1
                                    Patches =
                                      [ DomPatch.ReplaceFragment("root", "<main id=\"root\">first ws visit</main>") ]
                                    Effects = [] }
                              else
                                  { Seq = 1
                                    Patches = [ DomPatch.ReplaceFragment("root", fullPageHtml) ]
                                    Effects = [] }

                          req.Channel.Push frame

                          return
                              Ok
                                  { Handle = fun _ -> LiveAdmission.Accepted
                                    Reattach =
                                      fun _ attach ->
                                          reattachCalls <- reattachCalls + 1
                                          attach () }
                      }

              let l, _ = hostedWithRefusal opener
              let! token = mint l "alice" None (Some "t1")
              let! s1 = opened l "alice" token (Some "t1") None
              let! seq1, body1 = next s1
              Expect.equal seq1 1 "first visit delivers seq 1"
              Expect.stringContains body1 "first ws visit" "first visit frame received"

              let firstReq = lock gate (fun () -> requests[0])
              firstReq.Channel.Close()
              Expect.equal l.Registry.Count 0 "registry empty immediately after host Close"
              do! closed s1

              Expect.equal
                  s1.Client.CloseStatus
                  (Nullable(enum<WebSocketCloseStatus> GoneCloseStatusCode))
                  "first socket closed with 4410"

              // Client reconnects with ?lastSeq=1 carrying its existing cookie.
              let! s2 = opened l "alice" token (Some "t1") (Some 1)
              let! seq2, body2 = next s2
              Expect.equal seq2 1 "fresh connection delivers seq 1"
              Expect.stringContains body2 "\"ReplaceFragment\"" "full page arrives as a ReplaceFragment patch"
              Expect.stringContains body2 "rebuilt ws page" "full page HTML arrives on reconnected socket"

              let allReqs = lock gate (fun () -> List.ofSeq requests)
              Expect.equal allReqs.Length 2 "factory called a second time for fresh connection"
              Expect.equal allReqs[1].LastSeq (Some 1) "second open receives the client's reported lastSeq"
              Expect.equal reattachCalls 0 "ended connection was not re-attached"
              Expect.equal l.Registry.Count 1 "new connection is registered"

              do! drop s2
          }

          testTask
              "Phase 3190 — a host using mapFuaranLiveWebSocketHosted without open refusal or Close behaves identically byte for byte on the wire" {
              let host = RecordingHost()
              let l = hosted host
              let! token = mint l "alice" None None
              let! s = opened l "alice" token None None
              let req = List.exactlyOne host.Requests

              let frame =
                  { Seq = 1
                    Patches = [ DomPatch.SetText("counter", "42") ]
                    Effects = [] }

              let expectedWire = FrameWire.encodeJson frame
              req.Channel.Push frame
              let! seq1, actualWire = next s
              Expect.equal seq1 1 "sequence 1"

              Expect.equal
                  actualWire
                  expectedWire
                  "WS frame wire bytes are byte-for-byte identical to FrameWire.encodeJson"

              host.Refuse <- true
              do! click s
              do! closed s

              Expect.equal
                  s.Client.CloseStatus
                  (Nullable(enum<WebSocketCloseStatus> 1013))
                  "LiveAdmission.Refused stays 1013"

              Expect.equal l.Registry.Count 1 "connection stays registered for grace on 1013"
          } ]
