module Fuaran.UI.ServerDriven.AspNetCore.Tests.InboundTests

// ─── Phase 152 Track D: AspNetCore SSE+POST backend ──────────────
//
// The testable halves of the backend: Inbound.parseLiveEvent (POST body JSON
// → LiveEvent, with the connId stamped from the cookie not the body) and the
// ConnectionRegistry (thread-safe connId → connection routing). The SSE
// streaming handler + POST endpoint are thin ASP.NET glue, browser-verified.

open System
open System.IO
open System.Net
open System.Net.WebSockets
open System.Text
open System.Threading
open System.Threading.Tasks
open Expecto
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.Driver
open Fuaran.UI.ServerDriven.OriginCheck
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.AspNetCore
open Fuaran.UI.ServerDriven.AspNetCore.Tests.TestSupport

[<Tests>]
let inboundTests =
    testList
        "Inbound.parseLiveEvent"
        [ test "parses nodeId / event / lastSeq + a typed payload, connId from the cookie" {
              let json =
                  """{"nodeId":"sel","event":"change","payload":{"value":"a","count":3,"on":true},"lastSeq":7}"""

              let ev = Inbound.parseLiveEvent "conn-42" json

              Expect.equal ev.ConnId "conn-42" "connId stamped from the cookie, not the body"
              Expect.equal ev.NodeId "sel" "nodeId"
              Expect.equal ev.Event "change" "event"
              Expect.equal ev.LastSeq 7 "lastSeq"
              Expect.equal (Map.find "value" ev.Payload) (LiveValue.Str "a") "string payload value"
              Expect.equal (Map.find "count" ev.Payload) (LiveValue.Num 3.0) "number payload value"
              Expect.equal (Map.find "on" ev.Payload) (LiveValue.Bool true) "bool payload value"
          }

          test "a missing payload degrades to an empty map (G1 will reject downstream)" {
              let ev = Inbound.parseLiveEvent "c" """{"nodeId":"btn","event":"click"}"""
              Expect.isEmpty ev.Payload "no payload → empty map"
              Expect.equal ev.LastSeq 0 "missing lastSeq → 0"
          }

          test "a null payload value maps to LiveValue.Null" {
              let ev =
                  Inbound.parseLiveEvent "c" """{"nodeId":"sel","event":"change","payload":{"value":null}}"""

              Expect.equal (Map.find "value" ev.Payload) LiveValue.Null "null → LiveValue.Null"
          }

          test "junk fields degrade to safe empties (never throws past JSON parse)" {
              let ev = Inbound.parseLiveEvent "c" """{"unexpected":123}"""
              Expect.equal ev.NodeId "" "no nodeId → empty (G1 rejects)"
              Expect.equal ev.Event "" "no event → empty"
          }

          test "an out-of-Int32-range lastSeq degrades to 0, never overflows (Phase 211 M1)" {
              let ev =
                  Inbound.parseLiveEvent "c" """{"nodeId":"btn","event":"click","lastSeq":9999999999999}"""

              Expect.equal ev.LastSeq 0 "out-of-range lastSeq → 0 (no OverflowException)"
          } ]

// Phase 211 (C2/M1): the guarded parse both transports share — a malformed body
// is None (→ a clean 400 / WS skip), never an unhandled exception.
[<Tests>]
let guardedParseTests =
    testList
        "Inbound.tryParseLiveEvent (guarded, Phase 211)"
        [ test "a well-formed body parses to Some, connId stamped" {
              match Inbound.tryParseLiveEvent "conn-9" """{"nodeId":"btn","event":"click"}""" with
              | Some ev ->
                  Expect.equal ev.ConnId "conn-9" "connId stamped"
                  Expect.equal ev.NodeId "btn" "nodeId parsed"
              | None -> failtest "expected Some for a well-formed body"
          }

          test "a non-JSON body is None (default-deny → 400), never throws" {
              Expect.isNone (Inbound.tryParseLiveEvent "c" "not json at all {") "malformed → None"
          }

          test "an empty body is None, never throws" { Expect.isNone (Inbound.tryParseLiveEvent "c" "") "empty → None" }

          test "a structurally-valid-but-junk body is Some safe-empties (G1 rejects, not a parse failure)" {
              match Inbound.tryParseLiveEvent "c" """{"unexpected":123}""" with
              | Some ev ->
                  Expect.equal ev.NodeId "" "no nodeId → empty"
                  Expect.equal ev.Event "" "no event → empty"
              | None -> failtest "junk-but-valid JSON is not malformed — expected Some"
          }

          test "an out-of-range lastSeq still parses to Some with lastSeq 0 (M1)" {
              match Inbound.tryParseLiveEvent "c" """{"nodeId":"n","event":"click","lastSeq":9999999999999}""" with
              | Some ev -> Expect.equal ev.LastSeq 0 "out-of-range → 0, still Some"
              | None -> failtest "out-of-range lastSeq is not a parse failure — expected Some"
          }

          test "Phase 3036 — 1e500 numeric payload degrades safely without throwing or producing non-finite float" {
              let json =
                  """{"nodeId":"n","event":"change","payload":{"x":1e500,"y":-1e500,"ok":42.5}}"""

              match Inbound.tryParseLiveEvent "c" json with
              | Some ev ->
                  Expect.equal (Map.find "x" ev.Payload) LiveValue.Null "1e500 degrades to LiveValue.Null"
                  Expect.equal (Map.find "y" ev.Payload) LiveValue.Null "-1e500 degrades to LiveValue.Null"
                  Expect.equal (Map.find "ok" ev.Payload) (LiveValue.Num 42.5) "finite numbers still parse"
              | None -> failtest "overflowing numeric payload must not crash or drop valid JSON envelope"
          } ]

// A trivial ILiveConnection stub recording the events routed to it.
type private StubConn(sink: ResizeArray<LiveEvent>) =
    interface ILiveConnection with
        member _.Handle ev = sink.Add ev
        member _.Resync _ = ()
        member _.Channel = SseChannel()

[<Tests>]
let registryTests =
    testList
        "ConnectionRegistry"
        [ test "routes an event to the registered connection by id" {
              let sink = ResizeArray<LiveEvent>()
              let registry = ConnectionRegistry()
              registry.Add("c1", StubConn(sink))

              let ev =
                  { ConnId = "c1"
                    NodeId = "n"
                    Event = "click"
                    Payload = Map.empty
                    LastSeq = 0 }

              match registry.TryGet "c1" with
              | Some conn -> conn.Handle ev
              | None -> failtest "expected a registered connection"

              Expect.equal (List.ofSeq sink) [ ev ] "the event reached the right connection"
          }

          test "an unknown connId resolves to None (event dropped, default-deny)" {
              let registry = ConnectionRegistry()
              Expect.isNone (registry.TryGet "ghost") "no connection for an unknown id"
          }

          test "Remove deregisters and decrements the count" {
              let registry = ConnectionRegistry()
              registry.Add("c1", StubConn(ResizeArray()))
              registry.Add("c2", StubConn(ResizeArray()))
              Expect.equal registry.Count 2 "two live connections"
              registry.Remove "c1"
              Expect.equal registry.Count 1 "one after removal"
              Expect.isNone (registry.TryGet "c1") "removed connection is gone"
          } ]

let private postEventWithOrigin
    (configure: Endpoints.LiveAppConfig<int, int> -> Endpoints.LiveAppConfig<int, int>)
    (scheme: string)
    (host: string)
    (origin: string option)
    (secFetchSite: string option)
    =
    task {
        let rejections = ResizeArray<OriginRefusal>()

        let baseConfig =
            { Endpoints.defaultConfig (fun () ->
                  Driver.init
                      (DriverServices.create (fun _ -> ""))
                      (fun (_: int) (m: int) -> m)
                      (fun (_: int) -> Fuaran.UI.Fuaran.markdown "n" "")
                      0) with
                OnOriginRejected = fun reason -> rejections.Add reason }

        let config = configure baseConfig
        let app = WebApplication.CreateBuilder().Build()
        let registry = Endpoints.mapFuaranLive app config
        let sink = ResizeArray<LiveEvent>()
        registry.Add("c1", StubConn(sink))
        let token = ConnToken.sign config.Secret "" "c1"

        let ctx = DefaultHttpContext()
        ctx.RequestServices <- app.Services
        ctx.Request.Method <- "POST"
        ctx.Request.Scheme <- scheme

        if not (String.IsNullOrEmpty host) then
            ctx.Request.Host <- HostString host

        origin |> Option.iter (fun o -> ctx.Request.Headers["Origin"] <- o)

        secFetchSite
        |> Option.iter (fun s -> ctx.Request.Headers["Sec-Fetch-Site"] <- s)

        ctx.Request.Headers["Cookie"] <- $"{config.CookieName}={Uri.EscapeDataString token}"
        ctx.Request.Body <- new MemoryStream(Encoding.UTF8.GetBytes """{"nodeId":"n","event":"click"}""")

        let! answered = within ((delegateAt app config.EventPath).Invoke ctx)
        Expect.isTrue answered "the POST answers"
        return ctx.Response.StatusCode, sink.Count, List.ofSeq rejections
    }

[<Tests>]
let originCheckTests =
    testList
        "Phase 3356 — SSE event POST origin check"
        [ testTask "cross-origin event POST is refused 403, reaches hook, and never reaches the connection" {
              let! status, delivered, rejections =
                  postEventWithOrigin id "https" "app.example.com" (Some "https://evil.example.com") (Some "cross-site")

              Expect.equal status 403 "cross-origin event POST must be refused 403"
              Expect.equal delivered 0 "cross-origin event must never reach the connection"
              Expect.equal rejections [ OriginRefusal.OriginNotAllowed ] "rejection hook receives OriginNotAllowed"
          }

          testTask "event POST with no Origin and no Sec-Fetch-Site is refused 403 by default" {
              let! status, delivered, rejections = postEventWithOrigin id "https" "app.example.com" None None

              Expect.equal status 403 "no-Origin POST must be refused 403 by default"
              Expect.equal delivered 0 "no-Origin event must never reach the connection"
              Expect.equal rejections [ OriginRefusal.MissingOrigin ] "rejection hook receives MissingOrigin"
          }

          testTask "Origin: null and Sec-Fetch-Site: cross-site are refused 403 with distinct reasons" {
              let! statusNull, deliveredNull, rejectionsNull =
                  postEventWithOrigin id "https" "app.example.com" (Some "null") None

              Expect.equal statusNull 403 "Origin: null refused 403"
              Expect.equal deliveredNull 0 "Origin: null never reaches connection"
              Expect.equal rejectionsNull [ OriginRefusal.MalformedOrigin ] "hook receives MalformedOrigin"

              let! statusFetch, deliveredFetch, rejectionsFetch =
                  postEventWithOrigin id "https" "app.example.com" None (Some "cross-site")

              Expect.equal statusFetch 403 "Sec-Fetch-Site: cross-site refused 403"
              Expect.equal deliveredFetch 0 "cross-site fetch never reaches connection"

              Expect.equal
                  rejectionsFetch
                  [ OriginRefusal.CrossSiteFetchMetadata ]
                  "hook receives CrossSiteFetchMetadata"
          }

          testTask "same-origin event POST passes 204 and reaches the connection" {
              let! status, delivered, rejections =
                  postEventWithOrigin id "https" "app.example.com" (Some "https://app.example.com") (Some "same-origin")

              Expect.equal status 204 "same-origin POST is accepted"
              Expect.equal delivered 1 "event reaches the connection"
              Expect.isEmpty rejections "hook is not called on an allowed request"
          }

          testTask "listed AllowedOrigins admits configured origin and refuses unlisted" {
              let withList (c: Endpoints.LiveAppConfig<int, int>) =
                  { c with
                      AllowedOrigins = [ "https://portal.example.com" ] }

              let! okStatus, okDelivered, okRejections =
                  postEventWithOrigin
                      withList
                      "https"
                      "app.example.com"
                      (Some "https://portal.example.com")
                      (Some "cross-site")

              Expect.equal okStatus 204 "listed origin passes even with Sec-Fetch-Site: cross-site"
              Expect.equal okDelivered 1 "event reaches the connection"
              Expect.isEmpty okRejections "hook is not called"

              let! badStatus, badDelivered, badRejections =
                  postEventWithOrigin
                      withList
                      "https"
                      "app.example.com"
                      (Some "https://other.example.com")
                      (Some "cross-site")

              Expect.equal badStatus 403 "unlisted origin is refused 403"
              Expect.equal badDelivered 0 "unlisted event never reaches connection"
              Expect.equal badRejections [ OriginRefusal.OriginNotAllowed ] "hook receives OriginNotAllowed"
          }

          testTask "AllowNonBrowserCallers admits header-less POST while still refusing cross-origin" {
              let withNonBrowser (c: Endpoints.LiveAppConfig<int, int>) =
                  { c with AllowNonBrowserCallers = true }

              let! okStatus, okDelivered, okRejections =
                  postEventWithOrigin withNonBrowser "https" "app.example.com" None None

              Expect.equal okStatus 204 "non-browser caller with no Origin passes when opted in"
              Expect.equal okDelivered 1 "event reaches connection"
              Expect.isEmpty okRejections "hook is not called"

              let! badStatus, badDelivered, badRejections =
                  postEventWithOrigin
                      withNonBrowser
                      "https"
                      "app.example.com"
                      (Some "https://evil.example.com")
                      (Some "cross-site")

              Expect.equal badStatus 403 "cross-origin POST is still refused even when AllowNonBrowserCallers is true"
              Expect.equal badDelivered 0 "cross-origin event never reaches connection"
              Expect.equal badRejections [ OriginRefusal.OriginNotAllowed ] "hook receives OriginNotAllowed"
          } ]

// ─── Phase 3361: shared LiveLimits + SSE heartbeat ──────────────────────────

/// A response body that simulates a proxy with a strict idle timeout: if no
/// bytes are written/flushed for `proxyIdleTimeout`, the proxy aborts `onKill`
/// (linked to `ctx.RequestAborted`). Every wire write resets the proxy timer.
type private ProxyIdleBody(proxyIdleTimeout: TimeSpan, onKill: CancellationTokenSource) =
    inherit Stream()
    let gate = obj ()
    let buffer = new MemoryStream()
    let flushed = signal ()
    let firstWrite = signal ()
    let proxyCts = new CancellationTokenSource()
    let mutable killed = false
    let mutable disposed = false

    let reg =
        proxyCts.Token.Register(fun () ->
            killed <- true
            onKill.Cancel())

    let resetProxy () =
        lock gate (fun () ->
            if not disposed && not killed then
                try
                    proxyCts.CancelAfter proxyIdleTimeout
                with :? ObjectDisposedException ->
                    ())

    let append (bytes: byte[]) offset count =
        lock gate (fun () ->
            buffer.Write(bytes, offset, count)
            firstWrite.TrySetResult() |> ignore)

        resetProxy ()

    do resetProxy ()

    member _.Text = lock gate (fun () -> Encoding.UTF8.GetString(buffer.ToArray()))
    member _.Flushed = flushed.Task
    member _.FirstWrite = firstWrite.Task
    member _.WasKilledByProxy = killed

    override _.CanRead = false
    override _.CanSeek = false
    override _.CanWrite = true
    override _.Length = lock gate (fun () -> buffer.Length)

    override _.Position
        with get () = 0L
        and set _ = raise (NotSupportedException())

    override _.Flush() = flushed.TrySetResult() |> ignore

    override _.FlushAsync(_: CancellationToken) =
        flushed.TrySetResult() |> ignore
        Task.CompletedTask

    override _.Read(_: byte[], _: int, _: int) : int = raise (NotSupportedException())
    override _.Seek(_: int64, _: SeekOrigin) : int64 = raise (NotSupportedException())
    override _.SetLength(_: int64) = raise (NotSupportedException())
    override _.Write(bytes: byte[], offset: int, count: int) = append bytes offset count

    override _.WriteAsync(bytes: byte[], offset: int, count: int, _: CancellationToken) =
        append bytes offset count
        Task.CompletedTask

    override _.WriteAsync(bytes: ReadOnlyMemory<byte>, _: CancellationToken) =
        let copy = bytes.ToArray()
        append copy 0 copy.Length
        ValueTask()

    override _.Dispose(disposing: bool) =
        if disposing then
            lock gate (fun () -> disposed <- true)
            reg.Dispose()
            proxyCts.Dispose()
            buffer.Dispose()

        base.Dispose(disposing)

/// A duplex stream capturing the first raw WebSocket wire frame written by
/// `WebSocket.CreateFromStream` so we can verify RFC 6455 Ping opcode (`0x89`).
type private CaptureWsWireStream() =
    inherit Stream()

    let firstFrame =
        TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously)

    member _.FirstFrame = firstFrame.Task

    override _.CanRead = true
    override _.CanSeek = false
    override _.CanWrite = true
    override _.Length = 0L

    override _.Position
        with get () = 0L
        and set _ = raise (NotSupportedException())

    override _.Flush() = ()
    override _.Read(_: byte[], _: int, _: int) = 0

    override _.ReadAsync(_: byte[], _: int, _: int, ct: CancellationToken) : Task<int> =
        task {
            do! Task.Delay(Timeout.Infinite, ct)
            return 0
        }

    override _.ReadAsync(_: Memory<byte>, ct: CancellationToken) : ValueTask<int> =
        ValueTask<int>(
            task {
                do! Task.Delay(Timeout.Infinite, ct)
                return 0
            }
        )

    override _.Seek(_: int64, _: SeekOrigin) = raise (NotSupportedException())
    override _.SetLength(_: int64) = raise (NotSupportedException())

    override _.Write(bytes: byte[], offset: int, count: int) =
        if count > 0 then
            let copy = Array.sub bytes offset count
            firstFrame.TrySetResult copy |> ignore

    override _.WriteAsync(bytes: ReadOnlyMemory<byte>, _: CancellationToken) =
        if bytes.Length > 0 then
            firstFrame.TrySetResult(bytes.ToArray()) |> ignore

        ValueTask()

let private limitsUserHeader = "X-Test-User"

let private makeHostedSse (limits: LiveLimits) (onConnect: LiveConnectionRequest -> unit) =
    let config =
        { Endpoints.defaultAsyncConfig<int, int> () with
            ResolvePrincipal = fun ctx -> string ctx.Request.Headers[limitsUserHeader]
            Limits = limits }

    let connect: LiveHostConnectionFactory =
        fun req ->
            async {
                onConnect req

                return
                    { Handle = fun _ -> LiveAdmission.Accepted
                      Reattach = fun _ attach -> attach () }
            }

    let app = WebApplication.CreateBuilder().Build()
    let registry = Endpoints.mapFuaranLiveHosted app config connect
    registry.ReconnectGrace <- TimeSpan.Zero
    app, config, registry, delegateAt app config.StreamPath, delegateAt app config.EventPath

let private openSseStream
    (app: WebApplication)
    (streamDelegate: RequestDelegate)
    (ip: IPAddress)
    (principal: string)
    (aborted: CancellationToken)
    =
    let ctx = DefaultHttpContext()
    ctx.RequestServices <- app.Services
    ctx.Connection.RemoteIpAddress <- ip
    ctx.RequestAborted <- aborted

    if not (String.IsNullOrEmpty principal) then
        ctx.Request.Headers[limitsUserHeader] <- principal

    let body = new SharedBody()
    ctx.Response.Body <- body
    ctx, body, streamDelegate.Invoke ctx

[<Tests>]
let liveLimitsAndHeartbeatTests =
    testSequenced
    <| testList
        "Phase 3361 — SSE LiveLimits and heartbeat"
        [ testTask "SSE enforces MaxConnections and MaxConnectionsPerAddress with 429 and releases slots on end" {
              let limits =
                  { LiveLimits.defaults with
                      MaxConnections = 2
                      MaxConnectionsPerAddress = 1
                      MaxConnectionsPerPrincipal = 10
                      HeartbeatInterval = TimeSpan.Zero }

              let app, _, _, streamDel, _ = makeHostedSse limits ignore
              let ip1 = IPAddress.Parse "198.51.100.10"
              let ip2 = IPAddress.Parse "198.51.100.11"
              let ip3 = IPAddress.Parse "198.51.100.12"

              let a1 = new CancellationTokenSource()
              let _, b1, r1 = openSseStream app streamDel ip1 "alice" a1.Token
              let! ok1 = within b1.Flushed
              Expect.isTrue ok1 "first SSE stream from ip1 opens"

              // Second stream from ip1 exceeds MaxConnectionsPerAddress = 1 -> 429.
              let aDup = new CancellationTokenSource()
              let cDup, _, rDup = openSseStream app streamDel ip1 "bob" aDup.Token
              let! dupDone = within rDup
              Expect.isTrue dupDone "per-address excess SSE request ends immediately"
              Expect.equal cDup.Response.StatusCode 429 "per-address cap refuses with 429"
              aDup.Dispose()

              // Stream from ip2 is admitted up to MaxConnections = 2.
              let a2 = new CancellationTokenSource()
              let _, b2, r2 = openSseStream app streamDel ip2 "bob" a2.Token
              let! ok2 = within b2.Flushed
              Expect.isTrue ok2 "first SSE stream from ip2 opens (global = 2)"

              // Stream from ip3 hits MaxConnections = 2 -> 429.
              let a3 = new CancellationTokenSource()
              let c3, _, r3 = openSseStream app streamDel ip3 "carol" a3.Token
              let! gDone = within r3
              Expect.isTrue gDone "global excess SSE request ends immediately"
              Expect.equal c3.Response.StatusCode 429 "global cap refuses with 429"
              a3.Dispose()

              // Ending stream 1 releases both its ip1 slot and one global slot.
              a1.Cancel()
              let! ended1 = within r1
              Expect.isTrue ended1 "first stream ended cleanly"
              a1.Dispose()

              let aReopen = new CancellationTokenSource()
              let _, bReopen, rReopen = openSseStream app streamDel ip1 "alice" aReopen.Token
              let! okReopen = within bReopen.Flushed
              Expect.isTrue okReopen "slot release allows ip1 to open again"

              aReopen.Cancel()
              a2.Cancel()
              let! _ = within rReopen
              let! _ = within r2
              aReopen.Dispose()
              a2.Dispose()
          }

          testTask
              "SSE enforces MaxConnectionsPerPrincipal for non-empty principals and skips it when principal is empty" {
              let limits =
                  { LiveLimits.defaults with
                      MaxConnections = 10
                      MaxConnectionsPerAddress = 10
                      MaxConnectionsPerPrincipal = 1
                      HeartbeatInterval = TimeSpan.Zero }

              let app, _, _, streamDel, _ = makeHostedSse limits ignore
              let ip1 = IPAddress.Parse "198.51.100.20"
              let ip2 = IPAddress.Parse "198.51.100.21"
              let ip3 = IPAddress.Parse "198.51.100.22"

              let aAlice1 = new CancellationTokenSource()
              let _, bAlice1, rAlice1 = openSseStream app streamDel ip1 "alice" aAlice1.Token
              let! okAlice1 = within bAlice1.Flushed
              Expect.isTrue okAlice1 "alice's first stream opens"

              // Second stream for alice from a DIFFERENT IP still hits MaxConnectionsPerPrincipal = 1 -> 429.
              let aAlice2 = new CancellationTokenSource()
              let cAlice2, _, rAlice2 = openSseStream app streamDel ip2 "alice" aAlice2.Token
              let! alice2Done = within rAlice2
              Expect.isTrue alice2Done "per-principal excess ends immediately"
              Expect.equal cAlice2.Response.StatusCode 429 "per-principal cap refuses with 429"
              aAlice2.Dispose()

              // A different principal (bob) is admitted.
              let aBob = new CancellationTokenSource()
              let _, bBob, rBob = openSseStream app streamDel ip2 "bob" aBob.Token
              let! okBob = within bBob.Flushed
              Expect.isTrue okBob "different principal is admitted"

              // Empty principal "" bypasses MaxConnectionsPerPrincipal (3 streams > cap of 1 all admitted).
              let aAnon1 = new CancellationTokenSource()
              let aAnon2 = new CancellationTokenSource()
              let aAnon3 = new CancellationTokenSource()
              let _, bAnon1, rAnon1 = openSseStream app streamDel ip1 "" aAnon1.Token
              let _, bAnon2, rAnon2 = openSseStream app streamDel ip2 "" aAnon2.Token
              let _, bAnon3, rAnon3 = openSseStream app streamDel ip3 "" aAnon3.Token
              let! okAnon1 = within bAnon1.Flushed
              let! okAnon2 = within bAnon2.Flushed
              let! okAnon3 = within bAnon3.Flushed

              Expect.isTrue
                  (okAnon1 && okAnon2 && okAnon3)
                  "empty principal is not subject to MaxConnectionsPerPrincipal"

              // Releasing alice's first stream frees alice's principal slot.
              aAlice1.Cancel()
              let! _ = within rAlice1
              aAlice1.Dispose()
              let aAliceAgain = new CancellationTokenSource()

              let _, bAliceAgain, rAliceAgain =
                  openSseStream app streamDel ip3 "alice" aAliceAgain.Token

              let! okAliceAgain = within bAliceAgain.Flushed
              Expect.isTrue okAliceAgain "releasing alice's stream frees her principal slot"

              for cts in [ aBob; aAnon1; aAnon2; aAnon3; aAliceAgain ] do
                  cts.Cancel()

              for t in [ rBob; rAnon1; rAnon2; rAnon3; rAliceAgain ] do
                  let! _ = within t
                  ()

              for cts in [ aBob; aAnon1; aAnon2; aAnon3; aAliceAgain ] do
                  cts.Dispose()
          }

          testTask
              "SSE IdleTimeout closes a quiet stream even when heartbeats fire, while inbound POST activity resets it" {
              let limits =
                  { LiveLimits.defaults with
                      IdleTimeout = TimeSpan.FromMilliseconds 140.0
                      HeartbeatInterval = TimeSpan.FromMilliseconds 35.0 }

              let app, config, _, streamDel, eventDel = makeHostedSse limits ignore
              let ip = IPAddress.Parse "198.51.100.30"

              // 1. Quiet stream: heartbeats fire at ~35ms intervals, yet IdleTimeout still closes it!
              let aQuiet = new CancellationTokenSource()
              let _, bQuiet, rQuiet = openSseStream app streamDel ip "alice" aQuiet.Token
              let! flushed = within bQuiet.Flushed
              Expect.isTrue flushed "quiet stream opened"
              let! hbSeen = within (bQuiet.Contains LiveLimits.sseHeartbeatFrame)
              Expect.isTrue hbSeen "heartbeat comment arrived before idle timeout"
              let! closed = within rQuiet
              Expect.isTrue closed "quiet stream still closed on IdleTimeout despite heartbeats"
              Expect.isFalse (bQuiet.Text.Contains "id:") "heartbeat comment carries no id: line"
              aQuiet.Dispose()

              // 2. Active stream: inbound POST events reset IdleTimeout so the stream stays open past 140ms.
              let aActive = new CancellationTokenSource()
              let cActive, bActive, rActive = openSseStream app streamDel ip "bob" aActive.Token
              let! flushed2 = within bActive.Flushed
              Expect.isTrue flushed2 "active stream opened"
              let setCookie = string cActive.Response.Headers["Set-Cookie"]

              let token =
                  Uri.UnescapeDataString(setCookie.Substring(config.CookieName.Length + 1).Split(';').[0])

              for _ in 1..4 do
                  do! Task.Delay 55
                  let pCtx = DefaultHttpContext()
                  pCtx.RequestServices <- app.Services
                  pCtx.Request.Method <- "POST"
                  pCtx.Request.Scheme <- "https"
                  pCtx.Request.Host <- HostString "app.example.com"
                  pCtx.Request.Headers["Origin"] <- "https://app.example.com"
                  pCtx.Request.Headers[limitsUserHeader] <- "bob"
                  pCtx.Request.Headers["Cookie"] <- $"{config.CookieName}={Uri.EscapeDataString token}"
                  pCtx.Request.Body <- new MemoryStream(Encoding.UTF8.GetBytes """{"nodeId":"n","event":"click"}""")
                  let! postDone = within (eventDel.Invoke pCtx)
                  Expect.isTrue postDone "POST answered"
                  Expect.equal pCtx.Response.StatusCode 204 "POST accepted"

              Expect.isFalse
                  rActive.IsCompleted
                  "stream stayed open past IdleTimeout (220ms > 140ms) due to POST activity"

              aActive.Cancel()
              let! _ = within rActive
              aActive.Dispose()
          }

          testTask "a quiet SSE stream stays open past a simulated proxy idle timeout because of the heartbeat" {
              let proxyIdleTimeout = TimeSpan.FromMilliseconds 110.0

              // Positive arm: HeartbeatInterval (30ms) < proxyIdleTimeout (110ms) keeps stream alive past 260ms.
              let limitsWithHb =
                  { LiveLimits.defaults with
                      IdleTimeout = TimeSpan.Zero
                      HeartbeatInterval = TimeSpan.FromMilliseconds 30.0 }

              let appHb, _, _, streamHb, _ = makeHostedSse limitsWithHb ignore
              let proxyKillHb = new CancellationTokenSource()
              let proxyBodyHb = new ProxyIdleBody(proxyIdleTimeout, proxyKillHb)
              let ctxHb = DefaultHttpContext()
              ctxHb.RequestServices <- appHb.Services
              ctxHb.RequestAborted <- proxyKillHb.Token
              ctxHb.Response.Body <- proxyBodyHb

              let runHb = streamHb.Invoke ctxHb
              let! openedHb = within proxyBodyHb.Flushed
              Expect.isTrue openedHb "heartbeat stream opened"
              do! Task.Delay 260
              Expect.isFalse proxyBodyHb.WasKilledByProxy "simulated proxy must NOT kill a stream receiving heartbeats"
              Expect.isFalse runHb.IsCompleted "SSE stream stayed open well past the proxy idle timeout"

              Expect.stringContains
                  proxyBodyHb.Text
                  LiveLimits.sseHeartbeatFrame
                  "SSE heartbeat comment frames were written"

              Expect.isFalse (proxyBodyHb.Text.Contains "id:") "heartbeat frames emit no id: line"

              proxyKillHb.Cancel()
              let! _ = within runHb
              proxyBodyHb.Dispose()
              proxyKillHb.Dispose()

              // Falsifier arm: with HeartbeatInterval disabled, the SAME simulated proxy kills the quiet stream.
              let limitsNoHb =
                  { LiveLimits.defaults with
                      IdleTimeout = TimeSpan.Zero
                      HeartbeatInterval = TimeSpan.Zero }

              let appNoHb, _, _, streamNoHb, _ = makeHostedSse limitsNoHb ignore
              let proxyKillNoHb = new CancellationTokenSource()
              let proxyBodyNoHb = new ProxyIdleBody(proxyIdleTimeout, proxyKillNoHb)
              let ctxNoHb = DefaultHttpContext()
              ctxNoHb.RequestServices <- appNoHb.Services
              ctxNoHb.RequestAborted <- proxyKillNoHb.Token
              ctxNoHb.Response.Body <- proxyBodyNoHb

              let runNoHb = streamNoHb.Invoke ctxNoHb
              let! endedNoHb = within runNoHb
              Expect.isTrue endedNoHb "quiet stream without heartbeat ended"

              Expect.isTrue
                  proxyBodyNoHb.WasKilledByProxy
                  "simulated proxy killed the quiet stream when heartbeat was off"

              proxyBodyNoHb.Dispose()
              proxyKillNoHb.Dispose()
          }

          testTask "SSE enforces LiveLimits.OutboundQueueCapacity on the stream channel" {
              let limits =
                  { LiveLimits.defaults with
                      OutboundQueueCapacity = 2
                      HeartbeatInterval = TimeSpan.Zero }

              // Pushing 3 frames synchronously in Connect overflows a capacity-2 queue and closes the stream
              // after draining the 2 retained frames.
              let app, _, _, streamDel, _ =
                  makeHostedSse limits (fun req ->
                      for seq in 1..3 do
                          req.Channel.Push
                              { Seq = seq
                                Patches = []
                                Effects = [] })

              let a = new CancellationTokenSource()

              let _, body, run =
                  openSseStream app streamDel (IPAddress.Parse "198.51.100.40") "alice" a.Token

              let! ended = within run
              Expect.isTrue ended "overflowing OutboundQueueCapacity closes the SSE stream automatically"
              Expect.stringContains body.Text "id: 1" "first frame drained"
              Expect.stringContains body.Text "id: 2" "second frame drained"
              Expect.isFalse (body.Text.Contains "id: 3") "third overflowing frame was not enqueued"
              a.Dispose()
          }

          testTask "ManagedWebSocket with KeepAliveInterval and KeepAliveTimeoutFor emits RFC 6455 Ping (0x89)" {
              let wire = new CaptureWsWireStream()
              let interval = TimeSpan.FromMilliseconds 30.0

              let opts =
                  WebSocketCreationOptions(
                      IsServer = true,
                      KeepAliveInterval = interval,
                      KeepAliveTimeout = LiveConnectionLimiter.KeepAliveTimeoutFor interval
                  )

              let ws = WebSocket.CreateFromStream(wire, opts)
              let! got = within wire.FirstFrame
              Expect.isTrue got "ManagedWebSocket emitted a keepalive control frame"
              let bytes = wire.FirstFrame.Result
              Expect.isGreaterThanOrEqual bytes.Length 2 "RFC 6455 frame header present"
              Expect.equal bytes.[0] 0x89uy "FIN + opcode 0x9 (RFC 6455 Ping, not unsolicited Pong 0x8A)"
              ws.Dispose()
              wire.Dispose()
          } ]
