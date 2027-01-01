module Fuaran.UI.ServerDriven.AspNetCore.Tests.HostConnectionTests

// ─── Phase 3119: the event-stream transport serves a connection the host supplies ─
//
// `mapFuaranLiveHosted` beside `mapFuaranLive` and `mapFuaranLiveAsync`: a host
// that runs its own loop supplies the connection, and the transport keeps every
// check it makes for a session. Driven through the backend's own GET and POST
// `RequestDelegate`s against `DefaultHttpContext`s, so what is under test is the
// shipped endpoint glue. Every wait is a bounded, awaited signal that holds no
// thread (`TestSupport`).

open System
open System.IO
open System.Text
open System.Threading
open System.Threading.Tasks
open Expecto
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.Logging
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.AspNetCore
open Fuaran.UI.ServerDriven.AspNetCore.Endpoints
open Fuaran.UI.ServerDriven.AspNetCore.Tests.TestSupport

/// A host that runs its own loop, as far as a transport can see one: it records
/// every request its factory is handed and every event and re-attach its handlers
/// receive, and answers each event as `Refuse` says. A re-attach calls `attach`
/// under the host's own gate and then pushes one frame, numbered one past the
/// client's sequence, so a test sees the new stream drain the host's channel.
type private RecordingHost() =
    let gate = obj ()
    let requests = ResizeArray<LiveConnectionRequest>()
    let events = ResizeArray<string * LiveEvent>()
    let reattaches = ResizeArray<string * int>()

    member val Refuse = false with get, set
    member _.Requests = lock gate (fun () -> List.ofSeq requests)
    member _.Events = lock gate (fun () -> List.ofSeq events)
    member _.Reattaches = lock gate (fun () -> List.ofSeq reattaches)

    member this.Connect: LiveHostConnectionFactory =
        fun request ->
            async {
                lock gate (fun () -> requests.Add request)

                return
                    { Handle =
                        fun ev ->
                            lock gate (fun () -> events.Add((request.Key, ev)))

                            if this.Refuse then
                                LiveAdmission.Refused
                            else
                                LiveAdmission.Accepted
                      Reattach =
                        fun lastSeq attach ->
                            lock gate (fun () ->
                                attach ()
                                reattaches.Add((request.Key, lastSeq))

                                request.Channel.Push
                                    { Seq = lastSeq + 1
                                      Patches = []
                                      Effects = [] }) }
            }

/// The header the test principal resolver reads: the "authenticated" user.
let private userHeader = "X-Test-User"

type private Live =
    { App: WebApplication
      Stream: RequestDelegate
      Event: RequestDelegate
      Registry: ConnectionRegistry
      Config: LiveAppConfig<int, int> }

let private hostedWith (connect: LiveHostConnectionFactory) : Live =
    let config =
        { defaultAsyncConfig<int, int> () with
            ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
            MaxBodyBytes = 64L }

    let app = WebApplication.CreateBuilder().Build()
    let registry = mapFuaranLiveHosted app config connect

    { App = app
      Stream = delegateAt app config.StreamPath
      Event = delegateAt app config.EventPath
      Registry = registry
      Config = config }

/// In-memory logger provider to pin that thrown factories are logged at Error.
type private RecordingLoggerProvider() =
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

let private hostedWithRefusalAndConfig
    (configure: LiveAppConfig<int, int> -> LiveAppConfig<int, int>)
    (connect: LiveHostConnectionOpener)
    : Live * RecordingLoggerProvider =
    let config =
        { defaultAsyncConfig<int, int> () with
            ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
            MaxBodyBytes = 64L }
        |> configure

    let builder = WebApplication.CreateBuilder()
    let loggerProvider = new RecordingLoggerProvider()
    builder.Logging.ClearProviders() |> ignore
    builder.Logging.AddProvider(loggerProvider) |> ignore
    let app = builder.Build()
    let registry = mapFuaranLiveHostedWithRefusal app config connect

    { App = app
      Stream = delegateAt app config.StreamPath
      Event = delegateAt app config.EventPath
      Registry = registry
      Config = config },
    loggerProvider

let private hostedWithRefusal (connect: LiveHostConnectionOpener) : Live * RecordingLoggerProvider =
    hostedWithRefusalAndConfig id connect

let private hostedWithLogger (connect: LiveHostConnectionFactory) : Live * RecordingLoggerProvider =
    let config =
        { defaultAsyncConfig<int, int> () with
            ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
            MaxBodyBytes = 64L }

    let builder = WebApplication.CreateBuilder()
    let loggerProvider = new RecordingLoggerProvider()
    builder.Logging.ClearProviders() |> ignore
    builder.Logging.AddProvider(loggerProvider) |> ignore
    let app = builder.Build()
    let registry = mapFuaranLiveHosted app config connect

    { App = app
      Stream = delegateAt app config.StreamPath
      Event = delegateAt app config.EventPath
      Registry = registry
      Config = config },
    loggerProvider

let private hosted (host: RecordingHost) = hostedWith host.Connect

/// A request as `user`, carrying `cookie` (the correlation token a browser sends
/// back).
let private requestAs (l: Live) (user: string) (cookie: string option) =
    let ctx = DefaultHttpContext()
    ctx.RequestServices <- l.App.Services
    ctx.Request.Headers[userHeader] <- user

    cookie
    |> Option.iter (fun c -> ctx.Request.Headers["Cookie"] <- $"{l.Config.CookieName}={Uri.EscapeDataString c}")

    ctx

/// A GET on the stream path as `user`, naming `tab` and `lastEventId`. The
/// handler returns at its first real await, so the request runs on as a task.
let private openStream
    (l: Live)
    (aborted: CancellationToken)
    (user: string)
    (cookie: string option)
    (tab: string option)
    (lastEventId: int option)
    =
    let ctx = requestAs l user cookie
    ctx.RequestAborted <- aborted
    let body = new SharedBody()
    ctx.Response.Body <- body

    tab
    |> Option.iter (fun t -> ctx.Request.QueryString <- QueryString($"?tab={t}"))

    lastEventId
    |> Option.iter (fun id -> ctx.Request.Headers["Last-Event-ID"] <- string id)

    ctx, body, l.Stream.Invoke ctx

/// The correlation token the stream handler set.
let private tokenOf (l: Live) (ctx: HttpContext) =
    let cookie = string ctx.Response.Headers["Set-Cookie"]
    let prefix = l.Config.CookieName + "="
    Uri.UnescapeDataString(cookie.Substring(prefix.Length).Split(';').[0])

/// A POST of `body` on the event path as `user`; its status. `declared` is the
/// Content-Length the client advertises, when it advertises one.
let private post (l: Live) (user: string) (cookie: string option) (tab: string option) (declared: int64 option) body =
    task {
        let ctx = requestAs l user cookie
        ctx.Request.Method <- "POST"
        ctx.Request.Scheme <- "https"
        ctx.Request.Host <- HostString "app.example.com"
        ctx.Request.Headers["Origin"] <- "https://app.example.com"
        tab |> Option.iter (fun t -> ctx.Request.Headers[TabHeader] <- t)
        ctx.Request.Body <- new MemoryStream(Encoding.UTF8.GetBytes(body: string))
        declared |> Option.iter (fun n -> ctx.Request.ContentLength <- n)
        let! answered = within (l.Event.Invoke ctx)
        Expect.isTrue answered "the POST answers"
        return ctx.Response.StatusCode
    }

let private clickBody = """{"nodeId":"go","event":"click"}"""

/// An open stream: its running request, the token it set and its abort.
type private Opened =
    { Run: Task
      Token: string
      Abort: CancellationTokenSource }

    /// Drop the stream, as a client that went away does, and await its end.
    member this.Drop() : Task =
        task {
            this.Abort.Cancel()
            let! ended = within this.Run
            Expect.isTrue ended "the dropped stream's request ends"
        }

/// Open a stream as `user` for `tab` and await its registration.
let private openedAs (l: Live) (user: string) (cookie: string option) (tab: string option) : Task<Opened> =
    task {
        let abort = new CancellationTokenSource()
        let ctx, body, run = openStream l abort.Token user cookie tab None
        let! opened = within body.Flushed
        Expect.isTrue opened "the stream opened its connection"

        return
            { Run = run
              Token = tokenOf l ctx
              Abort = abort }
    }

[<Tests>]
let tests =
    testSequenced
    <| testList
        "Phase 3119 — the event-stream transport serves a connection the host supplies"
        [ testTask "the factory is handed the principal, the tab-scoped key, the channel and the client's sequence" {
              let host = RecordingHost()
              let l = hosted host
              let abort = new CancellationTokenSource()
              let _, body, run = openStream l abort.Token "alice" None (Some "t1") (Some 3)
              let! opened = within body.Flushed
              Expect.isTrue opened "the stream opened its connection"
              let request = host.Requests |> List.exactlyOne
              Expect.equal request.Principal "alice" "the resolved principal"
              Expect.stringEnds request.Key ".t1" "the minted id, scoped by the tab"
              Expect.equal request.LastSeq (Some 3) "the sequence the client reported"
              Expect.isFalse request.Lifetime.IsCancellationRequested "a live connection's lifetime runs"
              Expect.equal l.Registry.Count 1 "the connection is registered"

              request.Channel.Push { Seq = 7; Patches = []; Effects = [] }
              let! pushed = within (body.Contains "id: 7")
              Expect.isTrue pushed "a frame the host pushes reaches the stream"
              abort.Cancel()
              let! ended = within run
              Expect.isTrue ended "the stream ends with its client"
          }

          testTask "a forged, missing or cross-principal token is refused before the host's handler is called" {
              let host = RecordingHost()
              let l = hosted host
              let! (s: Opened) = openedAs l "alice" None None

              for label, user, cookie in
                  [ "forged", "alice", Some "forged"
                    "missing", "alice", None
                    "cross-principal", "bob", Some s.Token ] do
                  let! status = post l user cookie None None clickBody
                  Expect.equal status 401 $"a {label} token is refused 401"

              Expect.isEmpty host.Events "the host's handler was never called"
              let! status = post l "alice" (Some s.Token) None None clickBody
              Expect.equal status 204 "the bound token is accepted"
              Expect.equal host.Events.Length 1 "and reaches the handler"
              do! s.Drop()
          }

          testTask "an over-cap body and a malformed body never reach the host's handler" {
              let host = RecordingHost()
              let l = hosted host
              let! (s: Opened) = openedAs l "alice" None None

              let! overCap = post l "alice" (Some s.Token) None (Some 200L) (String('x', 200))
              Expect.equal overCap 413 "an over-cap body is refused 413"

              let chunkedOversize =
                  """{"nodeId":"go","event":"click","payload":{"pad":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}}"""

              let! chunkedOverCap = post l "alice" (Some s.Token) None None chunkedOversize

              Expect.equal
                  chunkedOverCap
                  413
                  "Phase 3036 — a chunked body with no Content-Length over MaxBodyBytes is refused 413"

              let! malformed = post l "alice" (Some s.Token) None None "not json"
              Expect.equal malformed 400 "a malformed body is refused 400"
              Expect.isEmpty host.Events "neither reached the handler"
              do! s.Drop()
          }

          testTask "an event for a tab reaches that tab's connection" {
              let host = RecordingHost()
              let l = hosted host
              let! (a: Opened) = openedAs l "alice" None (Some "a")
              let token = a.Token
              let! (b: Opened) = openedAs l "alice" (Some token) (Some "b")
              Expect.equal l.Registry.Count 2 "one connection per tab"

              let! toB = post l "alice" (Some token) (Some "b") None clickBody
              Expect.equal toB 204 "tab B's event is accepted"
              Expect.stringEnds (fst host.Events[0]) ".b" "at tab B's connection"
              let! toA = post l "alice" (Some token) (Some "a") None clickBody
              Expect.equal toA 204 "tab A's event is accepted"
              Expect.stringEnds (fst host.Events[1]) ".a" "at tab A's connection"
              do! a.Drop()
              do! b.Drop()
          }

          testTask "a re-attach inside the grace calls the host's re-attach with the client's sequence" {
              let host = RecordingHost()
              let l = hosted host
              let! (first: Opened) = openedAs l "alice" None (Some "a")
              let token = first.Token
              do! first.Drop()
              Expect.equal l.Registry.Count 1 "the connection is held for the reconnect"

              let secondAbort = new CancellationTokenSource()

              let _, body, secondRun =
                  openStream l secondAbort.Token "alice" (Some token) (Some "a") (Some 5)

              let! caughtUp = within (body.Contains "id: 6")
              Expect.isTrue caughtUp "the frame the host pushed after attaching reaches the new stream"
              let key = (List.exactlyOne host.Requests).Key
              Expect.equal host.Reattaches [ key, 5 ] "the host's re-attach was called once, with the client's sequence"
              Expect.equal host.Requests.Length 1 "and no second connection was opened"
              secondAbort.Cancel()
              let! _ = within secondRun
              ()
          }

          testTask "a refused event is answered 429 and the connection stays" {
              let host = RecordingHost()
              host.Refuse <- true
              let l = hosted host
              let! (s: Opened) = openedAs l "alice" None None
              let! status = post l "alice" (Some s.Token) None None clickBody
              Expect.equal status 429 "the client is told: too many requests"
              Expect.equal host.Events.Length 1 "the host was asked once"
              Expect.isFalse s.Run.IsCompleted "the stream stays open"
              Expect.equal l.Registry.Count 1 "and the connection registered"
              do! s.Drop()
          }

          testTask "a factory that never answers ends with its request" {
              let hanging: LiveHostConnectionFactory =
                  fun _ ->
                      async {
                          let! _ = Async.AwaitTask(TaskCompletionSource<unit>().Task)
                          return failwith "unreachable"
                      }

              let l = hostedWith hanging
              let abort = new CancellationTokenSource()
              let ctx, _, run = openStream l abort.Token "alice" None None None
              abort.Cancel()
              let! ended = within run
              Expect.isTrue ended "the request ends with its client"
              Expect.isFalse (ctx.Response.Headers.ContainsKey "Set-Cookie") "nothing was written to the response"
              Expect.equal l.Registry.Count 0 "and nothing is registered"
          }

          testTask
              "Phase 3190 — open refusal for each reason answers its status with no cookie, no stream headers, empty body, and releases the limiter slot" {
              for reason, expectedStatus in
                  [ LiveOpenRefusal.Unauthenticated, 401
                    LiveOpenRefusal.Forbidden, 403
                    LiveOpenRefusal.NotFound, 404
                    LiveOpenRefusal.Busy, 503 ] do
                  let mutable calls = 0
                  let mutable refuseNext = true

                  let opener: LiveHostConnectionOpener =
                      fun req ->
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

                  let abort = new CancellationTokenSource()
                  let ctx = requestAs l "alice" None
                  ctx.RequestAborted <- abort.Token
                  let body = new MemoryStream()
                  ctx.Response.Body <- body
                  let! ended = within (l.Stream.Invoke ctx)
                  Expect.isTrue ended $"refusal {reason} completes the request"
                  Expect.equal ctx.Response.StatusCode expectedStatus $"refusal {reason} answers {expectedStatus}"
                  Expect.isFalse (ctx.Response.Headers.ContainsKey "Set-Cookie") $"refusal {reason} sets no cookie"

                  Expect.isTrue
                      (String.IsNullOrEmpty ctx.Response.ContentType)
                      $"refusal {reason} writes no stream content-type"

                  Expect.equal body.Length 0L $"refusal {reason} writes an empty body"
                  Expect.equal l.Registry.Count 0 $"refusal {reason} registers nothing"

                  // Limiter slot was released: a subsequent non-refused request succeeds under MaxConnections = 1.
                  refuseNext <- false
                  let! (s: Opened) = openedAs l "alice" None None
                  Expect.equal calls 2 $"second open after {reason} reaches the opener"
                  Expect.equal l.Registry.Count 1 $"second open after {reason} registers cleanly"
                  do! s.Drop()
          }

          testTask
              "Phase 3190 — a factory that throws answers 500, logs the error, writes no cookie/body, and registers nothing" {
              let boom = InvalidOperationException "simulated host factory fault"

              let lHosted, logsHosted = hostedWithLogger (fun _ -> async { return raise boom })

              let ctx1 = requestAs lHosted "alice" None
              let body1 = new MemoryStream()
              ctx1.Response.Body <- body1
              let! ended1 = within (lHosted.Stream.Invoke ctx1)
              Expect.isTrue ended1 "throwing LiveHostConnectionFactory completes with 500"
              Expect.equal ctx1.Response.StatusCode 500 "throwing LiveHostConnectionFactory answers 500"
              Expect.isFalse (ctx1.Response.Headers.ContainsKey "Set-Cookie") "no cookie set on throw"
              Expect.equal body1.Length 0L "empty body on throw"
              Expect.equal lHosted.Registry.Count 0 "nothing registered on throw"

              Expect.isTrue
                  (logsHosted.Entries
                   |> List.exists (fun (lvl, ex, _) -> lvl = LogLevel.Error && ex = Some(boom :> exn)))
                  "error is logged via ILoggerFactory"

              let lRefusal, logsRefusal = hostedWithRefusal (fun _ -> async { return raise boom })

              let ctx2 = requestAs lRefusal "alice" None
              let body2 = new MemoryStream()
              ctx2.Response.Body <- body2
              let! ended2 = within (lRefusal.Stream.Invoke ctx2)
              Expect.isTrue ended2 "throwing LiveHostConnectionOpener completes with 500"
              Expect.equal ctx2.Response.StatusCode 500 "throwing LiveHostConnectionOpener answers 500"
              Expect.isFalse (ctx2.Response.Headers.ContainsKey "Set-Cookie") "no cookie set on opener throw"
              Expect.equal body2.Length 0L "empty body on opener throw"
              Expect.equal lRefusal.Registry.Count 0 "nothing registered on opener throw"

              Expect.isTrue
                  (logsRefusal.Entries
                   |> List.exists (fun (lvl, ex, _) -> lvl = LogLevel.Error && ex = Some(boom :> exn)))
                  "opener throw is logged via ILoggerFactory"
          }

          testTask
              "Phase 3190 — host channel Close deregisters immediately, answers 410 for valid token and keeps 401 for forged token" {
              let host = RecordingHost()
              let l = hosted host
              // Keep the default 30s ReconnectGrace to prove deregistration is immediate.
              Expect.equal l.Registry.ReconnectGrace ConnectionRegistry.DefaultReconnectGrace "default grace active"

              let! (s: Opened) = openedAs l "alice" None (Some "t1")
              let req = List.exactlyOne host.Requests
              Expect.equal l.Registry.Count 1 "connection registered while live"

              // Host ends the connection via request.Channel.Close().
              req.Channel.Close()
              Expect.equal l.Registry.Count 0 "connection leaves registry immediately on host Close (not after grace)"
              Expect.isTrue req.Lifetime.IsCancellationRequested "connection lifetime is cancelled on host Close"
              let! streamEnded = within s.Run
              Expect.isTrue streamEnded "open SSE stream ends once host closes its channel"

              // Calling Close a second time is idempotent.
              req.Channel.Close()
              Expect.equal l.Registry.Count 0 "repeated host Close is a no-op"

              // Event with the verified token for the ended connection -> 410 Gone.
              let! goneStatus = post l "alice" (Some s.Token) (Some "t1") None clickBody
              Expect.equal goneStatus 410 "verified token for ended connection answers 410 Gone"
              Expect.isEmpty host.Events "ended connection's handler is not called"

              // Forged, missing or cross-principal tokens still answer 401.
              for label, user, cookie in
                  [ "forged", "alice", Some "forged"
                    "missing", "alice", None
                    "cross-principal", "bob", Some s.Token ] do
                  let! status = post l user cookie (Some "t1") None clickBody
                  Expect.equal status 401 $"{label} token stays 401 after host close"
          }

          testTask
              "Phase 3190 — reconnect after host Close opens a fresh connection through the factory and delivers a full page" {
              let gate = obj ()
              let requests = ResizeArray<LiveConnectionRequest>()
              let mutable reattachCalls = 0

              let fullPageHtml = "<main id=\"root\">rebuilt page</main>"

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
                                      [ DomPatch.ReplaceFragment("root", "<main id=\"root\">first visit</main>") ]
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

              let abort1 = new CancellationTokenSource()
              let ctx1, body1, run1 = openStream l abort1.Token "alice" None (Some "t1") None
              let! firstFrame = within (body1.Contains "first visit")
              Expect.isTrue firstFrame "first visit receives initial frame"
              let token = tokenOf l ctx1
              let firstReq = lock gate (fun () -> requests[0])

              // Host ends connection 1.
              firstReq.Channel.Close()
              Expect.equal l.Registry.Count 0 "registry empty immediately after host Close"
              let! ended1 = within run1
              Expect.isTrue ended1 "first stream ends"

              // Client reconnects carrying cookie + Last-Event-ID: 1.
              let abort2 = new CancellationTokenSource()

              let _, body2, run2 =
                  openStream l abort2.Token "alice" (Some token) (Some "t1") (Some 1)

              let! rebuilt = within (body2.Contains "rebuilt page")
              Expect.isTrue rebuilt "reconnect after host Close receives a full page"
              let! hasReplace = within (body2.Contains "\"ReplaceFragment\"")
              Expect.isTrue hasReplace "full page arrives as a ReplaceFragment patch"

              let allReqs = lock gate (fun () -> List.ofSeq requests)
              Expect.equal allReqs.Length 2 "factory called a second time for fresh connection"
              Expect.equal allReqs[1].LastSeq (Some 1) "second open receives the client's reported Last-Event-ID"
              Expect.equal reattachCalls 0 "ended connection was not re-attached"
              Expect.equal l.Registry.Count 1 "new connection is registered"

              abort2.Cancel()
              let! ended2 = within run2
              Expect.isTrue ended2 "second stream ends cleanly"
          }

          testTask
              "Phase 3190 — a host using mapFuaranLiveHosted without open refusal or Close behaves identically byte for byte on the wire" {
              let host = RecordingHost()
              let l = hosted host
              let abort = new CancellationTokenSource()
              let ctx, body, run = openStream l abort.Token "alice" None None None
              let! opened = within body.Flushed
              Expect.isTrue opened "stream opens"

              let req = List.exactlyOne host.Requests

              let frame =
                  { Seq = 1
                    Patches = [ DomPatch.SetText("counter", "42") ]
                    Effects = [] }

              let expectedWire = FrameWire.encodeSse frame
              req.Channel.Push frame
              let! arrived = within (body.Contains "counter")
              Expect.isTrue arrived "frame arrived on wire"
              Expect.equal body.Text expectedWire "SSE wire bytes are byte-for-byte identical to FrameWire.encodeSse"

              let token = tokenOf l ctx
              let! okStatus = post l "alice" (Some token) None None clickBody
              Expect.equal okStatus 204 "accepted event stays 204"

              host.Refuse <- true
              let! refStatus = post l "alice" (Some token) None None clickBody
              Expect.equal refStatus 429 "refused event stays 429"
              Expect.equal l.Registry.Count 1 "connection stays registered on 429"

              abort.Cancel()
              let! ended = within run
              Expect.isTrue ended "stream ends cleanly"
          } ]
