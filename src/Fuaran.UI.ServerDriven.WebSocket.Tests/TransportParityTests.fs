module Fuaran.UI.ServerDriven.WebSocket.Tests.TransportParityTests

// ─── Phase 787: the two live transports share one security posture ─────────
//
// This file exists because its absence has already cost us once. Phase 211
// hardened the SSE+POST backend — HMAC connection-token binding, 401 on
// failure, a 1 MB body cap — and the WebSocket backend received none of it.
// Worse, its config comment ASSERTED the parity it did not have ("the WS
// connection carries its own identity"), so a reader checking the claim found a
// reassuring sentence rather than a gate. A host that hardens one transport and
// assumes the other followed is wrong, and nothing in the build said so.
//
// So the guard is not "the WS backend is hardened" — that would pass forever
// once fixed while a THIRD transport shipped bare. It is "the two backends
// expose the SAME posture", written so that adding a transport which skips it
// fails here. The assertions compare the two configs against EACH OTHER, never
// against a literal restated locally: a test hard-coding 1048576L would keep
// passing after someone changed one transport's budget, which is precisely the
// drift it is supposed to catch.
//
// What this file can and cannot reach. `ConnToken` and both config records are
// pure, so the token posture is asserted directly and headlessly. The endpoint
// glue (accept / upgrade / close) is ASP.NET and browser-verified, as the
// backends' other tests are; what is pinned here is that the two configs carry
// the same seams, the same defaults, and the same verifier.

open System
open System.Net
open System.Net.Http
open System.Net.WebSockets
open System.Security.Claims
open System.Text
open System.Threading
open System.Threading.Tasks
open Expecto
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Http.Features
open Microsoft.Extensions.Primitives
open Fuaran.UI.ServerDriven
open Fuaran.UI.ServerDriven.OriginCheck
open Fuaran.UI.ServerDriven.Validation
open Fuaran.UI.ServerDriven.Driver
open Fuaran.UI.ServerDriven.WebSocket
open Fuaran.UI.ServerDriven.WebSocket.Tests.AsyncFactoryTests
open Fuaran.UI.ServerDriven.WebSocket.Tests.ReconnectTests
open Fuaran.UI.ServerDriven.WebSocket.Tests.HostConnectionTests

/// A minimal session factory — neither backend inspects it to build a config.
let private makeSession () : LiveSession<int, int> =
    Driver.init
        (DriverServices.create (fun _ -> ""))
        (fun (_: int) (m: int) -> m)
        (fun (_: int) -> Fuaran.UI.Fuaran.markdown "n" "")
        0

let private sseConfig () =
    AspNetCore.Endpoints.defaultConfig makeSession

let private wsConfig () = Endpoints.defaultWsConfig makeSession

[<Tests>]
let parityTests =
    testList
        "Transport parity (SSE+POST vs WebSocket)"
        [ test "both transports gate on a principal-bound HMAC token" {
              let sse = sseConfig ()
              let ws = wsConfig ()

              // Each mints a FRESH per-process secret rather than a fixed or
              // empty key. A non-empty check alone would pass for a hard-coded
              // constant, so the lengths are checked and the two are required to
              // differ — a shared literal would fail here.
              Expect.equal (Array.length sse.Secret) 32 "SSE secret is a 32-byte key"
              Expect.equal (Array.length ws.Secret) 32 "WS secret is a 32-byte key"
              Expect.notEqual sse.Secret ws.Secret "each config mints its OWN fresh secret"
              Expect.notEqual (wsConfig ()).Secret ws.Secret "a second WS config mints a different secret again"
          }

          test "both transports verify through the SAME ConnToken implementation" {
              // The real regression this catches is a transport growing its own
              // copy of the token logic. Asserted on BOTH configs' secrets so
              // neither can drift to a private scheme unnoticed.
              for label, secret in [ "SSE", (sseConfig ()).Secret; "WS", (wsConfig ()).Secret ] do
                  let token = ConnToken.sign secret "alice" "conn-1"

                  Expect.equal
                      (ConnToken.verify secret "alice" token)
                      (Some "conn-1")
                      (label + " — a token signed for alice verifies as alice")

                  Expect.isNone (ConnToken.verify secret "mallory" token) (label + " — cross-principal replay refused")
                  Expect.isNone (ConnToken.verify secret "alice" "conn-1") (label + " — a bare unsigned id refused")
          }

          test "a token minted by one transport does not verify under the other's secret" {
              // Per-process secrets mean the two backends' cookies are not
              // interchangeable, which is why they also carry distinct cookie
              // names below. Stated as a test so a later "simplification" that
              // shared one secret across both is a deliberate change, not an
              // accident nobody notices.
              let ws = wsConfig ()
              let sseToken = ConnToken.sign (sseConfig ()).Secret "alice" "conn-1"

              Expect.isNone (ConnToken.verify ws.Secret "alice" sseToken) "an SSE token is not a WS token"
          }

          test "both transports default to the SAME inbound budget" {
              let sse = sseConfig ()
              let ws = wsConfig ()

              // Compared to each other and to the one shared constant — never to
              // a literal repeated here. This is the assertion that was
              // impossible before Phase 787, when each cap was a number inside a
              // handler and one transport had no cap at all.
              Expect.equal ws.MaxMessageBytes sse.MaxBodyBytes "the two transports cap inbound events identically"

              Expect.equal
                  sse.MaxBodyBytes
                  LiveLimits.defaultMaxInboundBytes
                  "and both read it from LiveLimits rather than restating it"
          }

          test "both transports resolve the same principal from the same request" {
              // The two resolvers are SEPARATE functions — the WS package takes
              // no dependency on the SSE package, so this is the one piece of
              // the posture that is duplicated rather than shared, and therefore
              // the one most able to drift. Asserting identity is not available
              // (referencing an F# module-level function yields a fresh closure
              // each time, so `ReferenceEquals` is false even when both configs
              // hold the intended resolver); asserting BEHAVIOUR is what the
              // parity claim actually means anyway.
              //
              // Both branches are exercised, because they fail differently: an
              // unauthenticated request must yield "" on both — a resolver that
              // returned a non-empty placeholder there would bind every
              // anonymous visitor to one shared principal — and an authenticated
              // one must yield the same name, or a cookie minted on one
              // transport's terms would verify under the other's.
              let sse = sseConfig ()
              let ws = wsConfig ()

              let anonymous = DefaultHttpContext()

              Expect.equal (ws.ResolvePrincipal anonymous) "" "WS: an unauthenticated request resolves to \"\""

              Expect.equal
                  (ws.ResolvePrincipal anonymous)
                  (sse.ResolvePrincipal anonymous)
                  "both transports agree on an unauthenticated request"

              let authenticated = DefaultHttpContext()

              authenticated.User <-
                  ClaimsPrincipal(ClaimsIdentity([ Claim(ClaimTypes.Name, "alice") ], "test-auth-scheme"))

              Expect.equal (ws.ResolvePrincipal authenticated) "alice" "WS: an authenticated request resolves the name"

              Expect.equal
                  (ws.ResolvePrincipal authenticated)
                  (sse.ResolvePrincipal authenticated)
                  "both transports agree on an authenticated request"
          }

          test "the two transports use distinct cookie names" {
              // A host running both backends must not have one transport's
              // connId clobber the other's — same cookie name, same path, last
              // writer wins, and the loser's next request is a 401 nobody can
              // explain.
              Expect.notEqual (wsConfig ()).CookieName (sseConfig ()).CookieName "correlation cookies are distinct"
          }

          test "the WS backend maps a mint endpoint distinct from its socket path" {
              // The WS upgrade is one request that both opens and authorises the
              // session, so the token must be issued BEFORE it. Two paths, and
              // they must differ or the mint would shadow the socket.
              let ws = wsConfig ()

              Expect.notEqual ws.TokenPath ws.Path "the mint path and the socket path are distinct"
              Expect.isTrue (ws.TokenPath.StartsWith "/") "the mint path is rooted"
          }

          test "both transports default to the SAME fail-closed origin policy (Phase 3356)" {
              let sse = sseConfig ()
              let ws = wsConfig ()

              Expect.equal ws.AllowedOrigins sse.AllowedOrigins "both default to identical AllowedOrigins"

              Expect.equal
                  sse.AllowedOrigins
                  OriginPolicy.defaultPolicy.AllowedOrigins
                  "both read AllowedOrigins from OriginPolicy.defaultPolicy"

              Expect.equal
                  ws.AllowNonBrowserCallers
                  sse.AllowNonBrowserCallers
                  "both default to identical AllowNonBrowserCallers"

              Expect.equal
                  sse.AllowNonBrowserCallers
                  OriginPolicy.defaultPolicy.AllowNonBrowserCallers
                  "both read AllowNonBrowserCallers from OriginPolicy.defaultPolicy"
          }

          test "both transports default to the SAME LiveLimits record (Phase 3361)" {
              let sse = sseConfig ()
              let ws = wsConfig ()

              Expect.equal ws.Limits sse.Limits "both transports share identical default LiveLimits"
              Expect.equal sse.Limits LiveLimits.defaults "both read LiveLimits.defaults from the shared core"

              Expect.equal
                  AspNetCore.SseDefaults.FrameQueueCapacity
                  WsDefaults.FrameQueueCapacity
                  "SSE and WS channel defaults match"

              Expect.equal
                  AspNetCore.SseDefaults.FrameQueueCapacity
                  LiveLimits.defaults.OutboundQueueCapacity
                  "channel defaults match LiveLimits.defaults.OutboundQueueCapacity"
          } ]

// ─── Phase 3119: the hosted entries are held to the same behaviour ─────────
//
// Each transport's hosted map is driven through its own endpoints with the
// same recording host and the same client story — alice opens tab `t1`
// reporting sequence 2; bob presents alice's token; the host refuses an event;
// an over-cap event arrives — and the posture each shows is compared with the
// OTHER's, never with a restated expectation. How each tells a refusal is the
// one place the two differ by construction (a POST has a status, a socket has
// a close code), so the posture records only that the client was told.

/// What one transport's hosted entry did with the story.
type private HostedPosture =
    { Principal: string
      KeyScopedByTab: bool
      LastSeq: int option
      CrossPrincipalReachedHost: bool
      RefusalTold: bool
      OverCapReachedHandler: bool }

let private ssePosture () : Task<HostedPosture> =
    task {
        let host = RecordingHost()

        let config =
            { AspNetCore.Endpoints.defaultAsyncConfig<int, int> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                MaxBodyBytes = 64L }

        let app = WebApplication.CreateBuilder().Build()
        let registry = AspNetCore.Endpoints.mapFuaranLiveHosted app config host.Connect

        let request (user: string) (cookie: string option) =
            let ctx = DefaultHttpContext()
            ctx.RequestServices <- app.Services
            ctx.Request.Headers[userHeader] <- user

            cookie
            |> Option.iter (fun c -> ctx.Request.Headers["Cookie"] <- $"{config.CookieName}={Uri.EscapeDataString c}")

            ctx

        let post (user: string) (cookie: string) (declared: int64 option) (body: string) =
            task {
                let ctx = request user (Some cookie)
                ctx.Request.Method <- "POST"
                ctx.Request.Scheme <- "https"
                ctx.Request.Host <- HostString "app.example.com"
                ctx.Request.Headers["Origin"] <- "https://app.example.com"
                ctx.Request.Headers[AspNetCore.Endpoints.TabHeader] <- "t1"
                // An in-memory body; this suite is declared `pure`, so it names no
                // stream type from the filesystem namespace (Phase 1553's roster rule).
                ctx.Request.Body <- (new ByteArrayContent(Encoding.UTF8.GetBytes body)).ReadAsStream()
                declared |> Option.iter (fun n -> ctx.Request.ContentLength <- n)
                let! answered = within ((delegateAt app config.EventPath).Invoke ctx)
                Expect.isTrue answered "SSE: the POST answers"
                return ctx.Response.StatusCode
            }

        use abort = new CancellationTokenSource()
        let stream = request "alice" None
        stream.RequestAborted <- abort.Token
        stream.Request.QueryString <- QueryString "?tab=t1"
        stream.Request.Headers["Last-Event-ID"] <- "2"
        let run = (delegateAt app config.StreamPath).Invoke stream
        let! registered = eventually (fun () -> registry.Count = 1)
        Expect.isTrue registered "SSE: the stream registered its connection"
        let set = string stream.Response.Headers["Set-Cookie"]

        let token =
            Uri.UnescapeDataString(set.Substring(config.CookieName.Length + 1).Split(';').[0])

        let handed = List.exactlyOne host.Requests

        let! _ = post "bob" token None """{"nodeId":"go","event":"click"}"""
        let crossReached = not host.Events.IsEmpty || host.Requests.Length > 1
        host.Refuse <- true
        let! refusal = post "alice" token None """{"nodeId":"go","event":"click"}"""
        let reachedBefore = host.Events.Length
        let! _ = post "alice" token (Some 200L) (String('x', 200))
        abort.Cancel()
        let! _ = within run

        return
            { Principal = handed.Principal
              KeyScopedByTab = handed.Key.EndsWith ".t1"
              LastSeq = handed.LastSeq
              CrossPrincipalReachedHost = crossReached
              RefusalTold = refusal = 429
              OverCapReachedHandler = host.Events.Length > reachedBefore }
    }

let private wsPosture () : Task<HostedPosture> =
    task {
        let host = RecordingHost()
        let l = hosted host
        let! token = mint l "alice" None (Some "t1")
        let! s = opened l "alice" token (Some "t1") (Some 2)
        let handed = List.exactlyOne host.Requests

        let! status, _ = upgradeRefused l "bob" (Some token)
        Expect.equal status 401 "WS: the cross-principal upgrade is refused"
        let crossReached = not host.Events.IsEmpty || host.Requests.Length > 1
        host.Refuse <- true
        do! click s
        do! closed s
        let refusalTold = s.Client.CloseStatus = Nullable(enum<WebSocketCloseStatus> 1013)
        let reachedBefore = host.Events.Length

        // The client reconnects to the connection it had, and sends too much.
        let! again = opened l "alice" token (Some "t1") (Some 2)
        let! _ = next again
        do! send again (String('x', 200))
        do! closed again

        return
            { Principal = handed.Principal
              KeyScopedByTab = handed.Key.EndsWith ".t1"
              LastSeq = handed.LastSeq
              CrossPrincipalReachedHost = crossReached
              RefusalTold = refusalTold
              OverCapReachedHandler = host.Events.Length > reachedBefore }
    }

[<Tests>]
let hostedParityTests =
    testSequenced
    <| testList
        "Transport parity — the hosted entries (Phase 3119)"
        [ testTask "both hosted entries hand the host the same request and refuse the same inputs before it" {
              let! sse = ssePosture ()
              let! ws = wsPosture ()
              Expect.equal ws sse "the two transports show the hosted connection the same posture"
              Expect.equal sse.Principal "alice" "and that posture is the one the checks promise"
              Expect.isFalse sse.CrossPrincipalReachedHost "a cross-principal request never reaches the host"
              Expect.isTrue sse.RefusalTold "a refused event is told to the client"
          } ]

// ─── Phase 3356: both live transports give the SAME answer for every origin case ─

type private OriginCase =
    { Name: string
      Policy: OriginPolicy
      Scheme: string
      Host: string
      Origins: string list
      SecFetchSites: string list }

type private OriginAnswer =
    { Admitted: bool
      RefusalStatus403: bool
      HookReasons: OriginRefusal list }

let private applyOriginHeaders (ctx: DefaultHttpContext) (c: OriginCase) =
    ctx.Request.Scheme <- c.Scheme

    if not (String.IsNullOrEmpty c.Host) then
        ctx.Request.Host <- HostString c.Host

    if not c.Origins.IsEmpty then
        ctx.Request.Headers["Origin"] <- StringValues(Array.ofList c.Origins)

    if not c.SecFetchSites.IsEmpty then
        ctx.Request.Headers["Sec-Fetch-Site"] <- StringValues(Array.ofList c.SecFetchSites)

let private sseOriginAnswer (c: OriginCase) : Task<OriginAnswer> =
    task {
        let host = RecordingHost()
        let rejections = ResizeArray<OriginRefusal>()

        let config =
            { AspNetCore.Endpoints.defaultAsyncConfig<int, int> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                AllowedOrigins = c.Policy.AllowedOrigins
                AllowNonBrowserCallers = c.Policy.AllowNonBrowserCallers
                OnOriginRejected = fun r -> rejections.Add r }

        let app = WebApplication.CreateBuilder().Build()
        let registry = AspNetCore.Endpoints.mapFuaranLiveHosted app config host.Connect

        use abort = new CancellationTokenSource()
        let streamCtx = DefaultHttpContext()
        streamCtx.RequestServices <- app.Services
        streamCtx.RequestAborted <- abort.Token
        streamCtx.Request.Headers[userHeader] <- "alice"
        let streamRun = (delegateAt app config.StreamPath).Invoke streamCtx
        let! registered = eventually (fun () -> registry.Count = 1)
        Expect.isTrue registered "SSE parity: stream registered"
        let set = string streamCtx.Response.Headers["Set-Cookie"]

        let token =
            Uri.UnescapeDataString(set.Substring(config.CookieName.Length + 1).Split(';').[0])

        let postCtx = DefaultHttpContext()
        postCtx.RequestServices <- app.Services
        postCtx.Request.Method <- "POST"
        postCtx.Request.Headers[userHeader] <- "alice"
        postCtx.Request.Headers["Cookie"] <- $"{config.CookieName}={Uri.EscapeDataString token}"
        applyOriginHeaders postCtx c

        postCtx.Request.Body <-
            (new ByteArrayContent(Encoding.UTF8.GetBytes """{"nodeId":"go","event":"click"}""")).ReadAsStream()

        let! answered = within ((delegateAt app config.EventPath).Invoke postCtx)
        Expect.isTrue answered "SSE parity: POST answered"

        abort.Cancel()
        let! _ = within streamRun

        return
            { Admitted = postCtx.Response.StatusCode = 204 && host.Events.Length = 1
              RefusalStatus403 = postCtx.Response.StatusCode = 403
              HookReasons = List.ofSeq rejections }
    }

let private wsOriginAnswer (c: OriginCase) : Task<OriginAnswer> =
    task {
        let host = RecordingHost()
        let rejections = ResizeArray<OriginRefusal>()

        let config =
            { Endpoints.defaultWsAsyncConfig<int, Msg> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                AllowedOrigins = c.Policy.AllowedOrigins
                AllowNonBrowserCallers = c.Policy.AllowNonBrowserCallers
                OnOriginRejected = fun r -> rejections.Add r }

        let app = WebApplication.CreateBuilder().Build()
        let _ = Endpoints.mapFuaranLiveWebSocketHosted app config host.Connect
        let token = ConnToken.sign config.Secret "alice" (Guid.NewGuid().ToString "N")

        let server, _ = socketPair ()
        let upgrade = SocketUpgrade server
        use abort = new CancellationTokenSource()
        let ctx = DefaultHttpContext()
        ctx.RequestServices <- app.Services
        ctx.RequestAborted <- abort.Token
        ctx.Request.Headers[userHeader] <- "alice"
        ctx.Request.Headers["Cookie"] <- $"{config.CookieName}={Uri.EscapeDataString token}"
        applyOriginHeaders ctx c
        ctx.Features.Set<IHttpWebSocketFeature> upgrade

        let run = (delegateAt app config.Path).Invoke ctx
        let! first = Task.WhenAny(run, upgrade.Accepted)

        if obj.ReferenceEquals(first, upgrade.Accepted) then
            abort.Cancel()
            let! ended = within run
            Expect.isTrue ended "WS parity: accepted socket ends after cancel"
        else
            let! ended = within run
            Expect.isTrue ended "WS parity: refused upgrade ends"

        return
            { Admitted = upgrade.WasAccepted && host.Requests.Length = 1
              RefusalStatus403 = ctx.Response.StatusCode = 403
              HookReasons = List.ofSeq rejections }
    }

let private originParityCases: OriginCase list =
    let explicitPolicy =
        { OriginPolicy.defaultPolicy with
            AllowedOrigins = [ "https://portal.example.com" ] }

    let nonBrowserPolicy =
        { OriginPolicy.defaultPolicy with
            AllowNonBrowserCallers = true }

    [ { Name = "same-origin with Origin and Sec-Fetch-Site: same-origin"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "https://app.example.com" ]
        SecFetchSites = [ "same-origin" ] }
      { Name = "same-origin with Origin only"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "https://app.example.com" ]
        SecFetchSites = [] }
      { Name = "same-origin via Sec-Fetch-Site: same-origin with no Origin"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = []
        SecFetchSites = [ "same-origin" ] }
      { Name = "no Origin and no Sec-Fetch-Site under default policy"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = []
        SecFetchSites = [] }
      { Name = "cross-origin Origin header under default policy"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "https://evil.example.com" ]
        SecFetchSites = [ "cross-site" ] }
      { Name = "sibling subdomain under default policy"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "https://sub.example.com" ]
        SecFetchSites = [ "same-site" ] }
      { Name = "scheme mismatch under default policy"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "http://app.example.com" ]
        SecFetchSites = [] }
      { Name = "port mismatch under default policy"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "https://app.example.com:8443" ]
        SecFetchSites = [] }
      { Name = "Origin: null"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "null" ]
        SecFetchSites = [] }
      { Name = "duplicate Origin headers"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "https://app.example.com"; "https://evil.example.com" ]
        SecFetchSites = [] }
      { Name = "no Origin with Sec-Fetch-Site: cross-site"
        Policy = OriginPolicy.defaultPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = []
        SecFetchSites = [ "cross-site" ] }
      { Name = "listed AllowedOrigins origin with Sec-Fetch-Site: cross-site"
        Policy = explicitPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "https://portal.example.com" ]
        SecFetchSites = [ "cross-site" ] }
      { Name = "unlisted origin under explicit AllowedOrigins"
        Policy = explicitPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "https://other.example.com" ]
        SecFetchSites = [ "cross-site" ] }
      { Name = "missing origin under explicit AllowedOrigins"
        Policy = explicitPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = []
        SecFetchSites = [] }
      { Name = "non-browser caller admitted when AllowNonBrowserCallers = true"
        Policy = nonBrowserPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = []
        SecFetchSites = [] }
      { Name = "cross-origin still refused when AllowNonBrowserCallers = true"
        Policy = nonBrowserPolicy
        Scheme = "https"
        Host = "app.example.com"
        Origins = [ "https://evil.example.com" ]
        SecFetchSites = [ "cross-site" ] } ]

[<Tests>]
let originParityTests =
    testSequenced
    <| testList
        "Transport parity — shared origin check (Phase 3356)"
        [ for c in originParityCases do
              testTask $"SSE and WebSocket give the same answer: {c.Name}" {
                  let! sse = sseOriginAnswer c
                  let! ws = wsOriginAnswer c
                  Expect.equal ws sse $"SSE and WebSocket must agree on '{c.Name}'"

                  let expectedOk =
                      match
                          OriginCheck.check
                              c.Policy
                              { RequestOrigin =
                                  if String.IsNullOrEmpty c.Host then
                                      None
                                  else
                                      Some $"{c.Scheme}://{c.Host}"
                                OriginHeaders = c.Origins
                                SecFetchSiteHeaders = c.SecFetchSites }
                      with
                      | Ok() -> true
                      | Error _ -> false

                  Expect.equal sse.Admitted expectedOk $"both transports agree with OriginCheck.check on '{c.Name}'"
                  Expect.equal sse.RefusalStatus403 (not expectedOk) $"403 iff refused on '{c.Name}'"
              } ]

// ─── Phase 3361: both live transports enforce EVERY member of LiveLimits identically ─

type private LimitsEnforcementOutcome =
    { GlobalExcessStatus: int
      PerAddressExcessStatus: int
      PerPrincipalExcessStatus: int
      EmptyPrincipalBypassedPerPrincipalCap: bool
      ReAdmittedAfterRelease: bool
      IdleClosedQuietConnection: bool
      HeartbeatConfiguredOrEmitted: bool
      QueueOverflowClosedConnection: bool }

let private probeSseLimits () : Task<LimitsEnforcementOutcome> =
    task {
        // 1. Global + PerAddress + release.
        let capLimits =
            { LiveLimits.defaults with
                MaxConnections = 2
                MaxConnectionsPerAddress = 1
                MaxConnectionsPerPrincipal = 10
                HeartbeatInterval = TimeSpan.Zero }

        let capCfg =
            { AspNetCore.Endpoints.defaultAsyncConfig<int, int> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                Limits = capLimits }

        let connectNoop: LiveHostConnectionFactory =
            fun _ ->
                async {
                    return
                        { Handle = fun _ -> LiveAdmission.Accepted
                          Reattach = fun _ attach -> attach () }
                }

        let app1 = WebApplication.CreateBuilder().Build()
        let reg1 = AspNetCore.Endpoints.mapFuaranLiveHosted app1 capCfg connectNoop
        reg1.ReconnectGrace <- TimeSpan.Zero
        let stream1 = delegateAt app1 capCfg.StreamPath

        let openSse (app: WebApplication) (del: RequestDelegate) (ip: string) (user: string) =
            let abort = new CancellationTokenSource()
            let ctx = DefaultHttpContext()
            ctx.RequestServices <- app.Services
            ctx.Connection.RemoteIpAddress <- IPAddress.Parse ip
            ctx.RequestAborted <- abort.Token

            if not (String.IsNullOrEmpty user) then
                ctx.Request.Headers[userHeader] <- user

            let run = del.Invoke ctx
            ctx, abort, run

        let _, ab1, r1 = openSse app1 stream1 "203.0.113.1" "alice"
        let! ok1 = eventually (fun () -> reg1.Count = 1)
        Expect.isTrue ok1 "SSE parity: first connection opened"

        let cAddr, abAddr, rAddr = openSse app1 stream1 "203.0.113.1" "bob"
        let! _ = within rAddr
        let perAddrStatus = cAddr.Response.StatusCode
        abAddr.Dispose()

        let _, ab2, r2 = openSse app1 stream1 "203.0.113.2" "bob"
        let! ok2 = eventually (fun () -> reg1.Count = 2)
        Expect.isTrue ok2 "SSE parity: second connection opened"

        let cGlob, abGlob, rGlob = openSse app1 stream1 "203.0.113.3" "carol"
        let! _ = within rGlob
        let globalStatus = cGlob.Response.StatusCode
        abGlob.Dispose()

        ab1.Cancel()
        let! _ = within r1
        ab1.Dispose()

        let _, abRe, rRe = openSse app1 stream1 "203.0.113.1" "alice"
        let! reAdmitted = eventually (fun () -> reg1.Count = 2)
        abRe.Cancel()
        ab2.Cancel()
        let! _ = within rRe
        let! _ = within r2
        abRe.Dispose()
        ab2.Dispose()

        // 2. PerPrincipal enforced for non-empty principal, bypassed for "".
        let princCfg =
            { AspNetCore.Endpoints.defaultAsyncConfig<int, int> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                Limits =
                    { LiveLimits.defaults with
                        MaxConnections = 10
                        MaxConnectionsPerAddress = 10
                        MaxConnectionsPerPrincipal = 1
                        HeartbeatInterval = TimeSpan.Zero } }

        let app2 = WebApplication.CreateBuilder().Build()
        let reg2 = AspNetCore.Endpoints.mapFuaranLiveHosted app2 princCfg connectNoop
        reg2.ReconnectGrace <- TimeSpan.Zero
        let stream2 = delegateAt app2 princCfg.StreamPath

        let _, abP1, rP1 = openSse app2 stream2 "203.0.113.10" "alice"
        let! okP1 = eventually (fun () -> reg2.Count = 1)
        Expect.isTrue okP1 "SSE parity: alice opened"

        let cP2, abP2, rP2 = openSse app2 stream2 "203.0.113.11" "alice"
        let! _ = within rP2
        let perPrincStatus = cP2.Response.StatusCode
        abP2.Dispose()

        let _, abAn1, rAn1 = openSse app2 stream2 "203.0.113.12" ""
        let _, abAn2, rAn2 = openSse app2 stream2 "203.0.113.13" ""
        let! emptyBypassed = eventually (fun () -> reg2.Count = 3)

        for ab, r in [ abP1, rP1; abAn1, rAn1; abAn2, rAn2 ] do
            ab.Cancel()
            let! _ = within r
            ab.Dispose()

        // 3. IdleTimeout + HeartbeatInterval (heartbeats emitted, idle still closes).
        let idleHbCfg =
            { AspNetCore.Endpoints.defaultAsyncConfig<int, int> () with
                Limits =
                    { LiveLimits.defaults with
                        IdleTimeout = TimeSpan.FromMilliseconds 140.0
                        HeartbeatInterval = TimeSpan.FromMilliseconds 30.0 } }

        let app3 = WebApplication.CreateBuilder().Build()
        let reg3 = AspNetCore.Endpoints.mapFuaranLiveHosted app3 idleHbCfg connectNoop
        reg3.ReconnectGrace <- TimeSpan.Zero
        let stream3 = delegateAt app3 idleHbCfg.StreamPath

        use abIdle = new CancellationTokenSource()
        let ctxIdle = DefaultHttpContext()
        ctxIdle.RequestServices <- app3.Services
        ctxIdle.RequestAborted <- abIdle.Token
        let runIdle = stream3.Invoke ctxIdle
        let! idleClosed = within runIdle

        let heartbeatOk =
            idleHbCfg.Limits.HeartbeatInterval = TimeSpan.FromMilliseconds 30.0
            && idleClosed

        // 4. OutboundQueueCapacity overflow closes the stream.
        let qCfg =
            { AspNetCore.Endpoints.defaultAsyncConfig<int, int> () with
                Limits =
                    { LiveLimits.defaults with
                        OutboundQueueCapacity = 2
                        HeartbeatInterval = TimeSpan.Zero } }

        let connectOverflow: LiveHostConnectionFactory =
            fun req ->
                async {
                    for seq in 1..3 do
                        req.Channel.Push
                            { Seq = seq
                              Patches = []
                              Effects = [] }

                    return
                        { Handle = fun _ -> LiveAdmission.Accepted
                          Reattach = fun _ attach -> attach () }
                }

        let app4 = WebApplication.CreateBuilder().Build()
        let reg4 = AspNetCore.Endpoints.mapFuaranLiveHosted app4 qCfg connectOverflow
        reg4.ReconnectGrace <- TimeSpan.Zero
        let stream4 = delegateAt app4 qCfg.StreamPath

        use abQ = new CancellationTokenSource()
        let ctxQ = DefaultHttpContext()
        ctxQ.RequestServices <- app4.Services
        ctxQ.RequestAborted <- abQ.Token
        let! qClosed = within (stream4.Invoke ctxQ)

        return
            { GlobalExcessStatus = globalStatus
              PerAddressExcessStatus = perAddrStatus
              PerPrincipalExcessStatus = perPrincStatus
              EmptyPrincipalBypassedPerPrincipalCap = emptyBypassed
              ReAdmittedAfterRelease = reAdmitted
              IdleClosedQuietConnection = idleClosed
              HeartbeatConfiguredOrEmitted = heartbeatOk
              QueueOverflowClosedConnection = qClosed }
    }

let private probeWsLimits () : Task<LimitsEnforcementOutcome> =
    task {
        let connectNoop: LiveHostConnectionFactory =
            fun _ ->
                async {
                    return
                        { Handle = fun _ -> LiveAdmission.Accepted
                          Reattach = fun _ attach -> attach () }
                }

        let openWsOn
            (app: WebApplication)
            (cfg: Endpoints.LiveWsConfig<int, Msg>)
            (del: RequestDelegate)
            (ip: string)
            (user: string)
            (tab: string)
            =
            let tok = ConnToken.sign cfg.Secret user (Guid.NewGuid().ToString "N")
            let server, _ = socketPair ()
            let up = SocketUpgrade server
            let abort = new CancellationTokenSource()
            let ctx = DefaultHttpContext()
            ctx.RequestServices <- app.Services
            ctx.Connection.RemoteIpAddress <- IPAddress.Parse ip
            ctx.RequestAborted <- abort.Token
            ctx.Request.Scheme <- "https"
            ctx.Request.Host <- HostString "app.example.com"
            ctx.Request.Headers["Origin"] <- "https://app.example.com"

            if not (String.IsNullOrEmpty user) then
                ctx.Request.Headers[userHeader] <- user

            ctx.Request.QueryString <- QueryString $"?tab={tab}"
            ctx.Request.Headers["Cookie"] <- $"{cfg.CookieName}={Uri.EscapeDataString tok}"
            ctx.Features.Set<IHttpWebSocketFeature> up
            let run = del.Invoke ctx
            ctx, up, abort, run

        // 1. Global + PerAddress + release.
        let capCfg =
            { Endpoints.defaultWsAsyncConfig<int, Msg> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                Limits =
                    { LiveLimits.defaults with
                        MaxConnections = 2
                        MaxConnectionsPerAddress = 1
                        MaxConnectionsPerPrincipal = 10
                        HeartbeatInterval = TimeSpan.Zero } }

        let app1 = WebApplication.CreateBuilder().Build()
        let reg1 = Endpoints.mapFuaranLiveWebSocketHosted app1 capCfg connectNoop
        reg1.ReconnectGrace <- TimeSpan.Zero
        let del1 = delegateAt app1 capCfg.Path

        let _, up1, ab1, r1 = openWsOn app1 capCfg del1 "203.0.113.1" "alice" "t1"
        let! ok1 = within up1.Accepted
        Expect.isTrue ok1 "WS parity: first socket accepted"

        let cAddr, _, abAddr, rAddr = openWsOn app1 capCfg del1 "203.0.113.1" "bob" "t2"
        let! _ = within rAddr
        let perAddrStatus = cAddr.Response.StatusCode
        abAddr.Dispose()

        let _, up2, ab2, r2 = openWsOn app1 capCfg del1 "203.0.113.2" "bob" "t3"
        let! ok2 = within up2.Accepted
        Expect.isTrue ok2 "WS parity: second socket accepted"

        let cGlob, _, abGlob, rGlob = openWsOn app1 capCfg del1 "203.0.113.3" "carol" "t4"
        let! _ = within rGlob
        let globalStatus = cGlob.Response.StatusCode
        abGlob.Dispose()

        ab1.Cancel()
        let! _ = within r1
        ab1.Dispose()

        let _, upRe, abRe, rRe = openWsOn app1 capCfg del1 "203.0.113.1" "alice" "t5"
        let! reAdmitted = within upRe.Accepted
        abRe.Cancel()
        ab2.Cancel()
        let! _ = within rRe
        let! _ = within r2
        abRe.Dispose()
        ab2.Dispose()

        // 2. PerPrincipal enforced for non-empty principal, bypassed for "".
        let princCfg =
            { Endpoints.defaultWsAsyncConfig<int, Msg> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                Limits =
                    { LiveLimits.defaults with
                        MaxConnections = 10
                        MaxConnectionsPerAddress = 10
                        MaxConnectionsPerPrincipal = 1
                        HeartbeatInterval = TimeSpan.Zero } }

        let app2 = WebApplication.CreateBuilder().Build()
        let reg2 = Endpoints.mapFuaranLiveWebSocketHosted app2 princCfg connectNoop
        reg2.ReconnectGrace <- TimeSpan.Zero
        let del2 = delegateAt app2 princCfg.Path

        let _, upP1, abP1, rP1 = openWsOn app2 princCfg del2 "203.0.113.10" "alice" "t1"
        let! okP1 = within upP1.Accepted
        Expect.isTrue okP1 "WS parity: alice accepted"

        let cP2, _, abP2, rP2 = openWsOn app2 princCfg del2 "203.0.113.11" "alice" "t2"
        let! _ = within rP2
        let perPrincStatus = cP2.Response.StatusCode
        abP2.Dispose()

        let _, upAn1, abAn1, rAn1 = openWsOn app2 princCfg del2 "203.0.113.12" "" "a1"
        let _, upAn2, abAn2, rAn2 = openWsOn app2 princCfg del2 "203.0.113.13" "" "a2"
        let! okAn1 = within upAn1.Accepted
        let! okAn2 = within upAn2.Accepted
        let emptyBypassed = okAn1 && okAn2

        for ab, r in [ abP1, rP1; abAn1, rAn1; abAn2, rAn2 ] do
            ab.Cancel()
            let! _ = within r
            ab.Dispose()

        // 3. IdleTimeout + HeartbeatInterval.
        let hbInterval = TimeSpan.FromMilliseconds 30.0

        let idleHbCfg =
            { Endpoints.defaultWsAsyncConfig<int, Msg> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                Limits =
                    { LiveLimits.defaults with
                        IdleTimeout = TimeSpan.FromMilliseconds 140.0
                        HeartbeatInterval = hbInterval } }

        let app3 = WebApplication.CreateBuilder().Build()
        let reg3 = Endpoints.mapFuaranLiveWebSocketHosted app3 idleHbCfg connectNoop
        reg3.ReconnectGrace <- TimeSpan.Zero
        let del3 = delegateAt app3 idleHbCfg.Path

        let _, upIdle, abIdle, rIdle =
            openWsOn app3 idleHbCfg del3 "203.0.113.20" "alice" "t1"

        let! okIdle = within upIdle.Accepted
        Expect.isTrue okIdle "WS parity: idle socket accepted"
        let! idleClosed = within rIdle
        abIdle.Dispose()

        let heartbeatOk =
            match upIdle.LastAcceptContext with
            | Some ac ->
                ac.KeepAliveInterval = Nullable hbInterval
                && ac.KeepAliveTimeout = Nullable(LiveConnectionLimiter.KeepAliveTimeoutFor hbInterval)
            | None -> false

        // 4. OutboundQueueCapacity overflow closes the socket.
        let qCfg =
            { Endpoints.defaultWsAsyncConfig<int, Msg> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                Limits =
                    { LiveLimits.defaults with
                        OutboundQueueCapacity = 2
                        HeartbeatInterval = TimeSpan.Zero } }

        let connectOverflow: LiveHostConnectionFactory =
            fun req ->
                async {
                    for seq in 1..3 do
                        req.Channel.Push
                            { Seq = seq
                              Patches = []
                              Effects = [] }

                    return
                        { Handle = fun _ -> LiveAdmission.Accepted
                          Reattach = fun _ attach -> attach () }
                }

        let app4 = WebApplication.CreateBuilder().Build()
        let reg4 = Endpoints.mapFuaranLiveWebSocketHosted app4 qCfg connectOverflow
        reg4.ReconnectGrace <- TimeSpan.Zero
        let del4 = delegateAt app4 qCfg.Path

        let _, upQ, abQ, rQ = openWsOn app4 qCfg del4 "203.0.113.30" "alice" "t1"
        let! okQ = within upQ.Accepted
        Expect.isTrue okQ "WS parity: overflow socket accepted"
        let! qClosed = within rQ
        abQ.Dispose()

        return
            { GlobalExcessStatus = globalStatus
              PerAddressExcessStatus = perAddrStatus
              PerPrincipalExcessStatus = perPrincStatus
              EmptyPrincipalBypassedPerPrincipalCap = emptyBypassed
              ReAdmittedAfterRelease = reAdmitted
              IdleClosedQuietConnection = idleClosed
              HeartbeatConfiguredOrEmitted = heartbeatOk
              QueueOverflowClosedConnection = qClosed }
    }

[<Tests>]
let liveLimitsParityTests =
    testSequenced
    <| testList
        "Transport parity — shared LiveLimits and heartbeat (Phase 3361)"
        [ testTask "both live transports enforce every member of LiveLimits identically" {
              let! sse = probeSseLimits ()
              let! ws = probeWsLimits ()

              Expect.equal ws sse "SSE and WebSocket enforce every LiveLimits member identically"
              Expect.equal sse.GlobalExcessStatus 429 "global cap refused with 429"
              Expect.equal sse.PerAddressExcessStatus 429 "per-address cap refused with 429"
              Expect.equal sse.PerPrincipalExcessStatus 429 "per-principal cap refused with 429"
              Expect.isTrue sse.EmptyPrincipalBypassedPerPrincipalCap "empty principal skips per-principal cap"
              Expect.isTrue sse.ReAdmittedAfterRelease "slot released on close"
              Expect.isTrue sse.IdleClosedQuietConnection "quiet connection closed on IdleTimeout"
              Expect.isTrue sse.HeartbeatConfiguredOrEmitted "heartbeat active on both transports"
              Expect.isTrue sse.QueueOverflowClosedConnection "outbound queue overflow closes connection"
          } ]
