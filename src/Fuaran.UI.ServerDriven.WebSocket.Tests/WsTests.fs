module Fuaran.UI.ServerDriven.WebSocket.Tests.WsTests

// ─── Phase 152 Track D: WebSocket backend (Backend 2) ──────────────
//
// The testable halves: the shared Inbound parse (WS message JSON → LiveEvent —
// the SAME core `Fuaran.UI.ServerDriven.Inbound` the SSE+POST backend uses since
// Phase 211, so the two transports cannot diverge) and WsChannel (Push enqueues
// → Reader drains, the IFuaranLiveChannel impl the send pump reads). The WS
// accept + send/receive loops are thin ASP.NET glue, browser-verified.

open System
open System.Threading
open Expecto
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Http.Features
open Fuaran.UI.Types
open Fuaran.ClientEffects
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.OriginCheck
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.WebSocket
open Fuaran.UI.ServerDriven.WebSocket.Tests.AsyncFactoryTests
open Fuaran.UI.ServerDriven.WebSocket.Tests.ReconnectTests

[<Tests>]
let inboundTests =
    testList
        "WS Inbound.parseLiveEvent"
        [ test "parses a WS message into a typed LiveEvent (connId server-assigned)" {
              let ev =
                  Inbound.parseLiveEvent "ws-1" """{"nodeId":"tab","event":"click","payload":{"index":2},"lastSeq":4}"""

              Expect.equal ev.ConnId "ws-1" "connId from the accept, not the body"
              Expect.equal ev.NodeId "tab" "nodeId"
              Expect.equal ev.Event "click" "event"
              Expect.equal ev.LastSeq 4 "lastSeq"
              Expect.equal (Map.find "index" ev.Payload) (LiveValue.Num 2.0) "numeric payload"
          }

          test "junk-but-valid degrades to safe empties (G1 rejects downstream)" {
              let ev = Inbound.parseLiveEvent "ws-1" """{"x":1}"""
              Expect.equal ev.NodeId "" "no nodeId"
              Expect.equal ev.Event "" "no event"
          }

          test "a malformed WS body is None via the shared guard — the recv loop skips it (Phase 211)" {
              Expect.isNone (Inbound.tryParseLiveEvent "ws-1" "}{ not json") "malformed → None (skip, no throw)"
          }

          test "an out-of-range lastSeq degrades to 0, never overflows (M1)" {
              let ev =
                  Inbound.parseLiveEvent "ws-1" """{"nodeId":"n","event":"click","lastSeq":9999999999999}"""

              Expect.equal ev.LastSeq 0 "out-of-range lastSeq → 0"
          } ]

[<Tests>]
let channelTests =
    testList
        "WsChannel"
        [ test "Push enqueues frames the Reader drains in order" {
              let channel = WsChannel()
              let iface = channel :> IFuaranLiveChannel

              let f1 =
                  { Seq = 1
                    Patches = [ DomPatch.SetText("a", "1") ]
                    Effects = [] }

              let f2 =
                  { Seq = 2
                    Patches = []
                    Effects = [ ClientEffect.Navigate("/x", NavigateTarget.Self) ] }

              iface.Push f1
              iface.Push f2

              let drained = ResizeArray<Frame>()
              let mutable frame = Unchecked.defaultof<Frame>

              while channel.Reader.TryRead(&frame) do
                  drained.Add frame

              Expect.equal (List.ofSeq drained) [ f1; f2 ] "frames drained in push order"
          }

          test "Close completes the queue" {
              let channel = WsChannel()
              (channel :> IFuaranLiveChannel).Close()
              Expect.isTrue channel.IsClosed "closed"
              // A completed reader yields no more items.
              let mutable frame = Unchecked.defaultof<Frame>
              Expect.isFalse (channel.Reader.TryRead(&frame)) "no items after close"
          } ]

// ─── Phase 212 tail: bounded WS frame queue ─────────────────────────────────
//
// The per-connection WS frame queue is bounded (WsDefaults.FrameQueueCapacity,
// overridable per channel) — the same stalled-reader guard as the SSE backend's
// SseChannel. On overflow the channel CLOSES (the send pump observes the
// completed queue and ends; the client's WS adapter reconnects and Resync
// replays via Frame.Seq) instead of growing server memory without limit.

let private frame seq : Frame =
    { Seq = seq
      Patches = []
      Effects = [] }

[<Tests>]
let boundedQueueTests =
    testList
        "Phase 212 tail — bounded WS frame queue"
        [ test "pushes under the cap are queued and drainable" {
              let channel = WsChannel(capacity = 4)
              let live = channel :> IFuaranLiveChannel
              [ 1; 2; 3 ] |> List.iter (frame >> live.Push)

              Expect.isFalse channel.IsClosed "under the cap the channel stays open"

              let drained =
                  [ 1..3 ]
                  |> List.map (fun _ ->
                      match channel.Reader.TryRead() with
                      | true, f -> f.Seq
                      | false, _ -> failtest "expected a queued frame")

              Expect.equal drained [ 1; 2; 3 ] "frames drain in push order"
          }

          test "a full queue closes the channel instead of growing" {
              let channel = WsChannel(capacity = 2)
              let live = channel :> IFuaranLiveChannel
              live.Push(frame 1)
              live.Push(frame 2)
              Expect.isFalse channel.IsClosed "at capacity but not overflowed"

              live.Push(frame 3) // overflow — the stalled-reader guard
              Expect.isTrue channel.IsClosed "overflow closes the channel"

              // The queue is completed: the retained frames drain, then the
              // reader observes completion (the send pump ends).
              let mutable count = 0
              let mutable draining = true

              while draining do
                  match channel.Reader.TryRead() with
                  | true, _ -> count <- count + 1
                  | false, _ -> draining <- false

              Expect.equal count 2 "the overflowing frame was not enqueued"
              Expect.isTrue channel.Reader.Completion.IsCompleted "the queue is completed for the send pump"
          }

          testAsync "queue completion ends the send pump's wait (WaitToReadAsync yields false)" {
              // The pump loops `WaitToReadAsync` → drain → repeat, and exits on
              // a false wait (the queue completed). A completed queue must
              // yield false, not hang — this is the pump's exit arm.
              let channel = WsChannel(capacity = 2)
              (channel :> IFuaranLiveChannel).Close()
              let! more = channel.Reader.WaitToReadAsync().AsTask() |> Async.AwaitTask
              Expect.isFalse more "a completed queue unblocks the pump with no more frames"
          }

          test "a push after Close is a no-op (no throw, still closed)" {
              let channel = WsChannel(capacity = 2)
              let live = channel :> IFuaranLiveChannel
              live.Close()
              live.Push(frame 1)
              Expect.isTrue channel.IsClosed "closed stays closed"
          }

          test "the default capacity mirrors the SSE documented cap" {
              Expect.equal
                  WsDefaults.FrameQueueCapacity
                  256
                  "documented default (mirrors SseDefaults.FrameQueueCapacity)"
          } ]

// ─── the token response is not cacheable ────────────────────────────────────
//
// The mint is a `GET` whose response carries a signed connection token in
// `Set-Cookie`, so a cache that kept it could hand one principal's token to
// another. Driven through the mapped endpoint, not a copy of its headers.

/// The response of `GET TokenPath` carrying `query`, under default config.
let private tokenResponse (query: string) =
    task {
        let config =
            Endpoints.defaultWsConfig (fun () ->
                Driver.init
                    (Driver.DriverServices.create (fun _ -> ""))
                    (fun (_: int) (m: int) -> m)
                    (fun (_: int) -> Fuaran.UI.Fuaran.markdown "n" "")
                    0)

        let app = WebApplication.CreateBuilder().Build()
        Endpoints.mapFuaranLiveWebSocket app config |> ignore

        let ctx = DefaultHttpContext()
        ctx.RequestServices <- app.Services
        ctx.Request.Scheme <- "https"
        ctx.Request.Host <- HostString "app.example.com"
        ctx.Request.Headers["Sec-Fetch-Site"] <- "same-origin"
        ctx.Request.QueryString <- QueryString query
        let! answered = within ((delegateAt app config.TokenPath).Invoke ctx)
        Expect.isTrue answered "the token request answers"
        return ctx.Response
    }

[<Tests>]
let tokenCacheTests =
    testList
        "WS token response caching"
        [ for label, query in [ "tabless", ""; "tab-scoped", $"?{Endpoints.TabQueryParameter}=t1" ] do
              testTask $"a {label} token response is Cache-Control: no-store" {
                  let! (response: HttpResponse) = tokenResponse query
                  Expect.equal response.StatusCode 204 "the token is minted"
                  Expect.isTrue (response.Headers.ContainsKey "Set-Cookie") "the response carries the token"
                  Expect.equal (string response.Headers["Cache-Control"]) "no-store" "no cache may keep the token"
              } ]

let private attemptWsUpgrade
    (configure: Endpoints.LiveWsConfig<int, int> -> Endpoints.LiveWsConfig<int, int>)
    (scheme: string)
    (host: string)
    (origin: string option)
    (secFetchSite: string option)
    =
    task {
        let rejections = ResizeArray<OriginRefusal>()

        let baseConfig =
            { Endpoints.defaultWsConfig (fun () ->
                  Driver.init
                      (Driver.DriverServices.create (fun _ -> ""))
                      (fun (_: int) (m: int) -> m)
                      (fun (_: int) -> Fuaran.UI.Fuaran.markdown "n" "")
                      0) with
                OnOriginRejected = fun reason -> rejections.Add reason }

        let config = configure baseConfig
        let app = WebApplication.CreateBuilder().Build()
        Endpoints.mapFuaranLiveWebSocket app config |> ignore
        let token = ConnToken.sign config.Secret "" "ws-c1"

        let server, _ = socketPair ()
        let upgrade = SocketUpgrade server
        use abort = new CancellationTokenSource()
        let ctx = DefaultHttpContext()
        ctx.RequestServices <- app.Services
        ctx.RequestAborted <- abort.Token
        ctx.Request.Scheme <- scheme

        if not (String.IsNullOrEmpty host) then
            ctx.Request.Host <- HostString host

        origin |> Option.iter (fun o -> ctx.Request.Headers["Origin"] <- o)

        secFetchSite
        |> Option.iter (fun s -> ctx.Request.Headers["Sec-Fetch-Site"] <- s)

        ctx.Request.Headers["Cookie"] <- $"{config.CookieName}={Uri.EscapeDataString token}"
        ctx.Features.Set<IHttpWebSocketFeature> upgrade

        let run = (delegateAt app config.Path).Invoke ctx
        let! first = System.Threading.Tasks.Task.WhenAny(run, upgrade.Accepted)

        if obj.ReferenceEquals(first, upgrade.Accepted) then
            abort.Cancel()
            let! ended = within run
            Expect.isTrue ended "accepted test socket ends cleanly after cancel"
        else
            let! ended = within run
            Expect.isTrue ended "refused upgrade ends immediately"

        return ctx.Response.StatusCode, upgrade.WasAccepted, List.ofSeq rejections
    }

[<Tests>]
let originCheckTests =
    testList
        "Phase 3356 — WebSocket upgrade and token origin check"
        [ testTask "upgrade with no Origin and no listed origins is refused 403 pre-accept and reaches hook" {
              let! status, accepted, rejections = attemptWsUpgrade id "https" "app.example.com" None None

              Expect.equal status 403 "no-Origin upgrade with empty AllowedOrigins must be refused 403"
              Expect.isFalse accepted "refused upgrade must never accept the socket"
              Expect.equal rejections [ OriginRefusal.MissingOrigin ] "rejection hook receives MissingOrigin"
          }

          testTask "cross-origin upgrade is refused 403 pre-accept and reaches hook" {
              let! status, accepted, rejections =
                  attemptWsUpgrade id "https" "app.example.com" (Some "https://evil.example.com") (Some "cross-site")

              Expect.equal status 403 "cross-origin upgrade refused 403"
              Expect.isFalse accepted "cross-origin socket never accepted"
              Expect.equal rejections [ OriginRefusal.OriginNotAllowed ] "rejection hook receives OriginNotAllowed"
          }

          testTask "same-origin upgrade passes and accepts the socket" {
              let! status, accepted, rejections =
                  attemptWsUpgrade id "https" "app.example.com" (Some "https://app.example.com") (Some "same-origin")

              Expect.notEqual status 403 "same-origin upgrade is not refused"
              Expect.isTrue accepted "same-origin socket is accepted"
              Expect.isEmpty rejections "rejection hook is not called"
          }

          testTask "listed AllowedOrigins admits configured origin and refuses unlisted" {
              let withList (c: Endpoints.LiveWsConfig<int, int>) =
                  { c with
                      AllowedOrigins = [ "https://portal.example.com" ] }

              let! okStatus, okAccepted, okRejections =
                  attemptWsUpgrade
                      withList
                      "https"
                      "app.example.com"
                      (Some "https://portal.example.com")
                      (Some "cross-site")

              Expect.notEqual okStatus 403 "listed origin is not refused"
              Expect.isTrue okAccepted "listed origin socket is accepted"
              Expect.isEmpty okRejections "rejection hook is not called"

              let! badStatus, badAccepted, badRejections =
                  attemptWsUpgrade
                      withList
                      "https"
                      "app.example.com"
                      (Some "https://other.example.com")
                      (Some "cross-site")

              Expect.equal badStatus 403 "unlisted origin refused 403"
              Expect.isFalse badAccepted "unlisted origin socket never accepted"
              Expect.equal badRejections [ OriginRefusal.OriginNotAllowed ] "rejection hook receives OriginNotAllowed"
          }

          testTask "AllowNonBrowserCallers admits no-Origin upgrade while still refusing cross-origin" {
              let withNonBrowser (c: Endpoints.LiveWsConfig<int, int>) =
                  { c with AllowNonBrowserCallers = true }

              let! okStatus, okAccepted, okRejections =
                  attemptWsUpgrade withNonBrowser "https" "app.example.com" None None

              Expect.notEqual okStatus 403 "non-browser upgrade is not refused when opted in"
              Expect.isTrue okAccepted "non-browser socket is accepted"
              Expect.isEmpty okRejections "rejection hook is not called"

              let! badStatus, badAccepted, badRejections =
                  attemptWsUpgrade
                      withNonBrowser
                      "https"
                      "app.example.com"
                      (Some "https://evil.example.com")
                      (Some "cross-site")

              Expect.equal badStatus 403 "cross-origin upgrade still refused when AllowNonBrowserCallers is true"
              Expect.isFalse badAccepted "cross-origin socket never accepted"
              Expect.equal badRejections [ OriginRefusal.OriginNotAllowed ] "rejection hook receives OriginNotAllowed"
          }

          testTask "token endpoint refuses missing or cross-origin and notifies hook" {
              let rejections = ResizeArray<OriginRefusal>()

              let config =
                  { Endpoints.defaultWsConfig (fun () ->
                        Driver.init
                            (Driver.DriverServices.create (fun _ -> ""))
                            (fun (_: int) (m: int) -> m)
                            (fun (_: int) -> Fuaran.UI.Fuaran.markdown "n" "")
                            0) with
                      OnOriginRejected = fun reason -> rejections.Add reason }

              let app = WebApplication.CreateBuilder().Build()
              Endpoints.mapFuaranLiveWebSocket app config |> ignore
              let tokenEndpoint = delegateAt app config.TokenPath

              let missingCtx = DefaultHttpContext()
              missingCtx.RequestServices <- app.Services
              missingCtx.Request.Scheme <- "https"
              missingCtx.Request.Host <- HostString "app.example.com"
              let! okMissing = within (tokenEndpoint.Invoke missingCtx)
              Expect.isTrue okMissing "missing-origin token request ends"
              Expect.equal missingCtx.Response.StatusCode 403 "token mint refuses missing origin 403"

              let evilCtx = DefaultHttpContext()
              evilCtx.RequestServices <- app.Services
              evilCtx.Request.Scheme <- "https"
              evilCtx.Request.Host <- HostString "app.example.com"
              evilCtx.Request.Headers["Origin"] <- "https://evil.example.com"
              let! okEvil = within (tokenEndpoint.Invoke evilCtx)
              Expect.isTrue okEvil "cross-origin token request ends"
              Expect.equal evilCtx.Response.StatusCode 403 "token mint refuses cross-origin 403"

              Expect.equal
                  (List.ofSeq rejections)
                  [ OriginRefusal.MissingOrigin; OriginRefusal.OriginNotAllowed ]
                  "token endpoint reports both origin refusals to the hook"
          } ]
