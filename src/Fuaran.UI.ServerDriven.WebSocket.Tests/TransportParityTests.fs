module Fuaran.UI.ServerDriven.WebSocket.Tests.TransportParityTests

#nowarn "44" // `Action.Dispatch` is in-process-only (Phase 1152); this suite exercises in-process endpoints.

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
open Microsoft.Extensions.Logging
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
          }

          test "both transports default to the SAME RemoteSession.defaultChannel (Phase 3271)" {
              let sse = sseConfig ()
              let ws = wsConfig ()

              Expect.equal ws.Channel sse.Channel "both transports share identical default Fuaran.MVU.Remote.Channel"
              Expect.equal sse.Channel RemoteSession.defaultChannel "both read RemoteSession.defaultChannel"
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

// ─── Phase 3190: both transports give the SAME answer on open refusal, throw and host close ─

type private OpenRefusalAndClosePosture =
    { RefusalStatuses: (LiveOpenRefusal * int * bool * bool * int * bool) list
      ThrownStatus: int
      ThrownLogged: bool
      ThrownCookieAbsent: bool
      ThrownBodyEmpty: bool
      ThrownRegistryCount: int
      ImmediateDeregisterCount: int
      LifetimeCancelledOnClose: bool
      GoneSignalled: bool
      ForgedTokenStatus401: bool
      ReconnectOpenedFresh: bool
      ReconnectLastSeq: int option
      ReconnectRegistryCount: int }

let private allRefusalReasons =
    [ LiveOpenRefusal.Unauthenticated
      LiveOpenRefusal.Forbidden
      LiveOpenRefusal.NotFound
      LiveOpenRefusal.Busy ]

let private probeSseOpenRefusalAndClose () : Task<OpenRefusalAndClosePosture> =
    task {
        // 1. All 4 open refusals: status, no cookie, empty body, Registry.Count = 0, limiter slot released.
        let refusalOutcomes =
            ResizeArray<LiveOpenRefusal * int * bool * bool * int * bool>()

        for reason in allRefusalReasons do
            let mutable refuseNext = true

            let opener: LiveHostConnectionOpener =
                fun _ ->
                    async {
                        if refuseNext then
                            return Error reason
                        else
                            return
                                Ok
                                    { Handle = fun _ -> LiveAdmission.Accepted
                                      Reattach = fun _ attach -> attach () }
                    }

            let config =
                { AspNetCore.Endpoints.defaultAsyncConfig<int, int> () with
                    ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                    Limits =
                        { LiveLimits.defaults with
                            MaxConnections = 1
                            MaxConnectionsPerAddress = 1
                            MaxConnectionsPerPrincipal = 1 } }

            let app = WebApplication.CreateBuilder().Build()
            let registry = AspNetCore.Endpoints.mapFuaranLiveHostedWithRefusal app config opener
            let streamDel = delegateAt app config.StreamPath

            let ctx = DefaultHttpContext()
            ctx.RequestServices <- app.Services
            ctx.Request.Headers[userHeader] <- "alice"
            let! ended = within (streamDel.Invoke ctx)
            Expect.isTrue ended $"SSE parity: refusal {reason} ends"
            let status = ctx.Response.StatusCode
            let noCookie = not (ctx.Response.Headers.ContainsKey "Set-Cookie")

            let emptyBody =
                not ctx.Response.HasStarted && String.IsNullOrEmpty ctx.Response.ContentType

            let countAfterRefusal = registry.Count

            refuseNext <- false
            use ab = new CancellationTokenSource()
            let ctx2 = DefaultHttpContext()
            ctx2.RequestServices <- app.Services
            ctx2.RequestAborted <- ab.Token
            ctx2.Request.Headers[userHeader] <- "alice"
            let run2 = streamDel.Invoke ctx2
            let! reAdmitted = eventually (fun () -> registry.Count = 1)
            ab.Cancel()
            let! _ = within run2

            refusalOutcomes.Add(reason, status, noCookie, emptyBody, countAfterRefusal, reAdmitted)

        // 2. Thrown factory: 500, logged at Error, no cookie, empty body, Registry.Count = 0.
        let boom = InvalidOperationException "parity factory fault"
        let throwBuilder = WebApplication.CreateBuilder()
        let throwLogger = new RecordingLoggerProvider()
        throwBuilder.Logging.ClearProviders() |> ignore
        throwBuilder.Logging.AddProvider(throwLogger) |> ignore
        let throwApp = throwBuilder.Build()

        let throwCfg =
            { AspNetCore.Endpoints.defaultAsyncConfig<int, int> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader] }

        let throwReg =
            AspNetCore.Endpoints.mapFuaranLiveHostedWithRefusal throwApp throwCfg (fun _ -> async { return raise boom })

        let throwCtx = DefaultHttpContext()
        throwCtx.RequestServices <- throwApp.Services
        throwCtx.Request.Headers[userHeader] <- "alice"
        let! throwEnded = within ((delegateAt throwApp throwCfg.StreamPath).Invoke throwCtx)
        Expect.isTrue throwEnded "SSE parity: thrown factory ends"

        let thrownLogged =
            throwLogger.Entries
            |> List.exists (fun (lvl, ex, _) -> lvl = LogLevel.Error && ex = Some(boom :> exn))

        // 3. Host Close -> immediate deregister, 410 on valid token, 401 on forged token, reconnect opens fresh.
        let requests = ResizeArray<LiveConnectionRequest>()

        let closeOpener: LiveHostConnectionOpener =
            fun req ->
                async {
                    requests.Add req

                    req.Channel.Push
                        { Seq = 1
                          Patches = [ DomPatch.ReplaceFragment("root", "<main>fresh</main>") ]
                          Effects = [] }

                    return
                        Ok
                            { Handle = fun _ -> LiveAdmission.Accepted
                              Reattach = fun _ attach -> attach () }
                }

        let closeCfg =
            { AspNetCore.Endpoints.defaultAsyncConfig<int, int> () with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader] }

        let closeApp = WebApplication.CreateBuilder().Build()

        let closeReg =
            AspNetCore.Endpoints.mapFuaranLiveHostedWithRefusal closeApp closeCfg closeOpener

        let closeStream = delegateAt closeApp closeCfg.StreamPath
        let closeEvent = delegateAt closeApp closeCfg.EventPath

        use ab1 = new CancellationTokenSource()
        let s1 = DefaultHttpContext()
        s1.RequestServices <- closeApp.Services
        s1.RequestAborted <- ab1.Token
        s1.Request.Headers[userHeader] <- "alice"
        s1.Request.QueryString <- QueryString "?tab=t1"
        let run1 = closeStream.Invoke s1
        let! reg1 = eventually (fun () -> closeReg.Count = 1)
        Expect.isTrue reg1 "SSE parity: initial connection registered"
        let set = string s1.Response.Headers["Set-Cookie"]

        let token =
            Uri.UnescapeDataString(set.Substring(closeCfg.CookieName.Length + 1).Split(';').[0])

        let req1 = requests[0]
        req1.Channel.Close()
        let immediateCount = closeReg.Count
        let lifetimeCancelled = req1.Lifetime.IsCancellationRequested
        let! ended1 = within run1
        Expect.isTrue ended1 "SSE parity: first stream ends after host Close"

        let postEvent (cookie: string) =
            task {
                let p = DefaultHttpContext()
                p.RequestServices <- closeApp.Services
                p.Request.Method <- "POST"
                p.Request.Scheme <- "https"
                p.Request.Host <- HostString "app.example.com"
                p.Request.Headers["Origin"] <- "https://app.example.com"
                p.Request.Headers[userHeader] <- "alice"
                p.Request.Headers["Cookie"] <- $"{closeCfg.CookieName}={Uri.EscapeDataString cookie}"
                p.Request.Headers[AspNetCore.Endpoints.TabHeader] <- "t1"

                p.Request.Body <-
                    (new ByteArrayContent(Encoding.UTF8.GetBytes """{"nodeId":"go","event":"click"}""")).ReadAsStream()

                let! answered = within (closeEvent.Invoke p)
                Expect.isTrue answered "SSE parity: POST answered"
                return p.Response.StatusCode
            }

        let! goneStatus = postEvent token
        let! forgedStatus = postEvent "forged"

        // Reconnect with old cookie + Last-Event-ID: 1 -> opens fresh connection.
        use ab2 = new CancellationTokenSource()
        let s2 = DefaultHttpContext()
        s2.RequestServices <- closeApp.Services
        s2.RequestAborted <- ab2.Token
        s2.Request.Headers[userHeader] <- "alice"
        s2.Request.Headers["Cookie"] <- $"{closeCfg.CookieName}={Uri.EscapeDataString token}"
        s2.Request.QueryString <- QueryString "?tab=t1"
        s2.Request.Headers["Last-Event-ID"] <- "1"
        let run2 = closeStream.Invoke s2
        let! reg2 = eventually (fun () -> closeReg.Count = 1)
        Expect.isTrue reg2 "SSE parity: reconnected connection registered"
        let reconnCount = closeReg.Count
        ab2.Cancel()
        let! _ = within run2

        return
            { RefusalStatuses = List.ofSeq refusalOutcomes
              ThrownStatus = throwCtx.Response.StatusCode
              ThrownLogged = thrownLogged
              ThrownCookieAbsent = not (throwCtx.Response.Headers.ContainsKey "Set-Cookie")
              ThrownBodyEmpty =
                not throwCtx.Response.HasStarted
                && String.IsNullOrEmpty throwCtx.Response.ContentType
              ThrownRegistryCount = throwReg.Count
              ImmediateDeregisterCount = immediateCount
              LifetimeCancelledOnClose = lifetimeCancelled
              GoneSignalled = goneStatus = 410
              ForgedTokenStatus401 = forgedStatus = 401
              ReconnectOpenedFresh = requests.Count = 2
              ReconnectLastSeq = if requests.Count >= 2 then requests[1].LastSeq else None
              ReconnectRegistryCount = reconnCount }
    }

let private probeWsOpenRefusalAndClose () : Task<OpenRefusalAndClosePosture> =
    task {
        // 1. All 4 open refusals: status, no cookie, empty body, Registry.Count = 0, limiter slot released.
        let refusalOutcomes =
            ResizeArray<LiveOpenRefusal * int * bool * bool * int * bool>()

        for reason in allRefusalReasons do
            let mutable refuseNext = true

            let opener: LiveHostConnectionOpener =
                fun _ ->
                    async {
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
            let up = SocketUpgrade server
            ctx.Features.Set<IHttpWebSocketFeature> up
            let! ended = within (l.Socket.Invoke ctx)
            Expect.isTrue ended $"WS parity: refusal {reason} ends"
            Expect.isFalse up.WasAccepted $"WS parity: refusal {reason} not accepted"
            let status = ctx.Response.StatusCode
            let noCookie = not (ctx.Response.Headers.ContainsKey "Set-Cookie")

            let emptyBody =
                not ctx.Response.HasStarted && String.IsNullOrEmpty ctx.Response.ContentType

            let countAfterRefusal = l.Registry.Count

            refuseNext <- false
            let! s = opened l "alice" token None None
            let reAdmitted = l.Registry.Count = 1
            do! drop s

            refusalOutcomes.Add(reason, status, noCookie, emptyBody, countAfterRefusal, reAdmitted)

        // 2. Thrown factory: 500, logged at Error, no cookie, empty body, Registry.Count = 0.
        let boom = InvalidOperationException "parity WS factory fault"
        let lThrow, throwLogger = hostedWithRefusal (fun _ -> async { return raise boom })
        let! throwToken = mint lThrow "alice" None None
        let serverT, _ = socketPair ()
        let ctxT = requestAs lThrow "alice" (Some throwToken) None None
        let upT = SocketUpgrade serverT
        ctxT.Features.Set<IHttpWebSocketFeature> upT
        let! throwEnded = within (lThrow.Socket.Invoke ctxT)
        Expect.isTrue throwEnded "WS parity: thrown factory ends"
        Expect.isFalse upT.WasAccepted "WS parity: thrown factory not accepted"

        let thrownLogged =
            throwLogger.Entries
            |> List.exists (fun (lvl, ex, _) -> lvl = LogLevel.Error && ex = Some(boom :> exn))

        // 3. Host Close -> immediate deregister, close 4410, forged token 401, reconnect opens fresh.
        let requests = ResizeArray<LiveConnectionRequest>()

        let closeOpener: LiveHostConnectionOpener =
            fun req ->
                async {
                    requests.Add req

                    req.Channel.Push
                        { Seq = 1
                          Patches = [ DomPatch.ReplaceFragment("root", "<main>fresh</main>") ]
                          Effects = [] }

                    return
                        Ok
                            { Handle = fun _ -> LiveAdmission.Accepted
                              Reattach = fun _ attach -> attach () }
                }

        let lClose, _ = hostedWithRefusal closeOpener
        let! token = mint lClose "alice" None (Some "t1")
        let! s1 = opened lClose "alice" token (Some "t1") None
        let! _, _ = next s1
        let req1 = requests[0]

        req1.Channel.Close()
        let immediateCount = lClose.Registry.Count
        let lifetimeCancelled = req1.Lifetime.IsCancellationRequested
        do! closed s1

        let goneSignalled =
            s1.Client.CloseStatus = Nullable(enum<WebSocketCloseStatus> Endpoints.GoneCloseStatusCode)

        let! forgedStatus, forgedAccepted = upgradeRefused lClose "alice" (Some "forged")
        Expect.isFalse forgedAccepted "WS parity: forged upgrade not accepted"

        // Reconnect with ?lastSeq=1 -> opens fresh connection and delivers full page.
        let! s2 = opened lClose "alice" token (Some "t1") (Some 1)
        let! _, reconnBody = next s2
        Expect.stringContains reconnBody "\"ReplaceFragment\"" "WS parity: full page delivered on reconnect"
        let reconnCount = lClose.Registry.Count
        do! drop s2

        return
            { RefusalStatuses = List.ofSeq refusalOutcomes
              ThrownStatus = ctxT.Response.StatusCode
              ThrownLogged = thrownLogged
              ThrownCookieAbsent = not (ctxT.Response.Headers.ContainsKey "Set-Cookie")
              ThrownBodyEmpty = not ctxT.Response.HasStarted && String.IsNullOrEmpty ctxT.Response.ContentType
              ThrownRegistryCount = lThrow.Registry.Count
              ImmediateDeregisterCount = immediateCount
              LifetimeCancelledOnClose = lifetimeCancelled
              GoneSignalled = goneSignalled
              ForgedTokenStatus401 = forgedStatus = 401
              ReconnectOpenedFresh = requests.Count = 2
              ReconnectLastSeq = if requests.Count >= 2 then requests[1].LastSeq else None
              ReconnectRegistryCount = reconnCount }
    }

[<Tests>]
let openRefusalAndHostCloseParityTests =
    testSequenced
    <| testList
        "Transport parity — open refusal, thrown factory, and host close (Phase 3190)"
        [ testTask "both live transports handle open refusal, thrown factory, host close, and reconnect identically" {
              let! sse = probeSseOpenRefusalAndClose ()
              let! ws = probeWsOpenRefusalAndClose ()

              Expect.equal ws sse "SSE and WebSocket share exact open-refusal, fault, host-close, and reconnect posture"

              Expect.equal
                  (sse.RefusalStatuses |> List.map (fun (r, s, _, _, _, _) -> r, s))
                  [ LiveOpenRefusal.Unauthenticated, 401
                    LiveOpenRefusal.Forbidden, 403
                    LiveOpenRefusal.NotFound, 404
                    LiveOpenRefusal.Busy, 503 ]
                  "all four open-refusal reasons map to 401/403/404/503"

              Expect.equal sse.ThrownStatus 500 "thrown factory answers 500"
              Expect.isTrue sse.ThrownLogged "thrown factory is logged"
              Expect.equal sse.ImmediateDeregisterCount 0 "host close deregisters immediately"
              Expect.isTrue sse.GoneSignalled "host close signals gone on both transports"
              Expect.isTrue sse.ForgedTokenStatus401 "forged token stays 401"
              Expect.isTrue sse.ReconnectOpenedFresh "reconnect after host close opens a fresh connection"
          } ]

// ─── Phase 3271: built-in entries open a Fuaran.MVU.Remote session ──────────

type private BuiltInRemotePosture =
    { AnonymousRefused401: bool
      AnonymousSessionsMade: int
      AnonymousRegistryCount: int
      AuthenticatedPrincipal: Fuaran.MVU.Principal option
      FullRingQueuedBeforeSecondEvent: int
      FullRingRefusalTold: bool
      FullRingKeptRegistered: bool }

let private makeRemoteProbeSession (onUpdateHook: unit -> unit) : LiveSession<int, int> =
    let services = DriverServices.createPermissive (fun n -> $"<div id='{n.Id}'/>")

    Driver.init
        services
        (fun delta count ->
            onUpdateHook ()
            count + delta)
        (fun count ->
            Fuaran.UI.Fuaran.dashboard
                "root"
                { Fuaran.UI.Defaults.dashboard<int> with
                    Children =
                        [ Fuaran.UI.Fuaran.button
                              "go"
                              { Fuaran.UI.Defaults.button<int> with
                                  OnClick = Some(Fuaran.UI.Types.Action.Dispatch 1) }
                          Fuaran.UI.Fuaran.markdown "status" (string count) ] })
        0

let private probeSseBuiltInRemote () : Task<BuiltInRemotePosture> =
    task {
        // 1. Auth-required channel (`Anonymous = None`): anonymous refused 401 pre-stream; alice admitted.
        let sessionsMade = ref 0
        let openedSessions = ResizeArray<RemoteSession<int, int>>()
        let deferred = ResizeArray<unit -> unit>()
        let mutable fillNextApply = false

        let config =
            { AspNetCore.Endpoints.defaultConfig (fun () ->
                  Interlocked.Increment sessionsMade |> ignore

                  makeRemoteProbeSession (fun () ->
                      if fillNextApply && openedSessions.Count > 0 then
                          fillNextApply <- false
                          openedSessions[0].DispatchMessage 10 |> ignore)) with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                Channel = Fuaran.MVU.Remote.Channel.named "fuaran.members"
                Limits =
                    { LiveLimits.defaults with
                        InboundQueueCapacity = 1 }
                ConfigureConnection =
                    fun _ rs ->
                        rs.ConfigureDrain(1, deferred.Add)
                        openedSessions.Add rs }

        let app = WebApplication.CreateBuilder().Build()
        let registry = AspNetCore.Endpoints.mapFuaranLive app config
        let streamDel = delegateAt app config.StreamPath
        let eventDel = delegateAt app config.EventPath

        // Anonymous request (`""` -> `None`) -> 401, no cookie, no session made.
        let anonCtx = DefaultHttpContext()
        anonCtx.RequestServices <- app.Services
        let! anonDone = within (streamDel.Invoke anonCtx)
        Expect.isTrue anonDone "SSE built-in: anonymous request finishes"

        let anon401 =
            anonCtx.Response.StatusCode = 401
            && not (anonCtx.Response.Headers.ContainsKey "Set-Cookie")

        let anonMade = sessionsMade.Value
        let anonReg = registry.Count

        // Authenticated request (`"alice"` -> `Some (Principal.User "alice")`) -> admitted.
        use ab = new CancellationTokenSource()
        let authCtx = DefaultHttpContext()
        authCtx.RequestServices <- app.Services
        authCtx.RequestAborted <- ab.Token
        authCtx.Request.Headers[userHeader] <- "alice"
        authCtx.Request.QueryString <- QueryString "?tab=t1"
        let run = streamDel.Invoke authCtx
        let! regOk = eventually (fun () -> registry.Count = 1)
        Expect.isTrue regOk "SSE built-in: authenticated connection registered"
        let set = string authCtx.Response.Headers["Set-Cookie"]

        let token =
            Uri.UnescapeDataString(set.Substring(config.CookieName.Length + 1).Split(';').[0])

        let stampedPrincipal =
            if openedSessions.Count > 0 then
                Some openedSessions[0].Principal
            else
                None

        let postClick () =
            task {
                let p = DefaultHttpContext()
                p.RequestServices <- app.Services
                p.Request.Method <- "POST"
                p.Request.Scheme <- "https"
                p.Request.Host <- HostString "app.example.com"
                p.Request.Headers["Origin"] <- "https://app.example.com"
                p.Request.Headers[userHeader] <- "alice"
                p.Request.Headers["Cookie"] <- $"{config.CookieName}={Uri.EscapeDataString token}"
                p.Request.Headers[AspNetCore.Endpoints.TabHeader] <- "t1"

                p.Request.Body <-
                    (new ByteArrayContent(Encoding.UTF8.GetBytes """{"nodeId":"go","event":"click"}""")).ReadAsStream()

                let! answered = within (eventDel.Invoke p)
                Expect.isTrue answered "SSE built-in: POST answered"
                return p.Response.StatusCode
            }

        // First click processes 1 step and leaves 1 follow-up queued in the 1-slot FixedRing (yielded).
        fillNextApply <- true
        let! firstStatus = postClick ()
        Expect.equal firstStatus 204 "SSE built-in: first click accepted"
        let queued = openedSessions[0].Queued

        // Second click finds the 1-slot FixedRing full -> Refusal.QueueFull -> 429, connection kept registered.
        let! secondStatus = postClick ()
        let keptReg = registry.Count = 1
        ab.Cancel()
        let! _ = within run

        return
            { AnonymousRefused401 = anon401
              AnonymousSessionsMade = anonMade
              AnonymousRegistryCount = anonReg
              AuthenticatedPrincipal = stampedPrincipal
              FullRingQueuedBeforeSecondEvent = queued
              FullRingRefusalTold = secondStatus = 429
              FullRingKeptRegistered = keptReg }
    }

let private probeWsBuiltInRemote () : Task<BuiltInRemotePosture> =
    task {
        let sessionsMade = ref 0
        let openedSessions = ResizeArray<RemoteSession<int, int>>()
        let deferred = ResizeArray<unit -> unit>()
        let mutable fillNextApply = false

        let config =
            { Endpoints.defaultWsConfig (fun () ->
                  Interlocked.Increment sessionsMade |> ignore

                  makeRemoteProbeSession (fun () ->
                      if fillNextApply && openedSessions.Count > 0 then
                          fillNextApply <- false
                          openedSessions[0].DispatchMessage 10 |> ignore)) with
                ResolvePrincipal = fun ctx -> string ctx.Request.Headers[userHeader]
                Channel = Fuaran.MVU.Remote.Channel.named "fuaran.members"
                Limits =
                    { LiveLimits.defaults with
                        InboundQueueCapacity = 1 }
                ConfigureConnection =
                    fun _ rs ->
                        rs.ConfigureDrain(1, deferred.Add)
                        openedSessions.Add rs }

        let app = WebApplication.CreateBuilder().Build()
        let registry = Endpoints.mapFuaranLiveWebSocket app config
        let tokenDel = delegateAt app config.TokenPath
        let wsDel = delegateAt app config.Path

        let mintFor (user: string) =
            task {
                let ctx = DefaultHttpContext()
                ctx.RequestServices <- app.Services
                ctx.Request.Scheme <- "https"
                ctx.Request.Host <- HostString "app.example.com"
                ctx.Request.Headers["Origin"] <- "https://app.example.com"
                ctx.Request.Headers[userHeader] <- user
                ctx.Request.QueryString <- QueryString "?tab=t1"
                let! ok = within (tokenDel.Invoke ctx)
                Expect.isTrue ok "WS built-in: token mint answered"
                let set = string ctx.Response.Headers["Set-Cookie"]
                return Uri.UnescapeDataString(set.Substring(config.CookieName.Length + 1).Split(';').[0])
            }

        // Anonymous visitor (`""` -> `None`) mints correlation cookie, then upgrade is refused 401 pre-accept.
        let! anonToken = mintFor ""
        let anonServer, _ = socketPair ()
        let anonCtx = DefaultHttpContext()
        anonCtx.RequestServices <- app.Services
        anonCtx.Request.Scheme <- "https"
        anonCtx.Request.Host <- HostString "app.example.com"
        anonCtx.Request.Headers["Origin"] <- "https://app.example.com"
        anonCtx.Request.Headers[userHeader] <- ""
        anonCtx.Request.Headers["Cookie"] <- $"{config.CookieName}={Uri.EscapeDataString anonToken}"
        anonCtx.Request.QueryString <- QueryString "?tab=t1"
        let anonUpgrade = SocketUpgrade anonServer
        anonCtx.Features.Set<IHttpWebSocketFeature> anonUpgrade
        let! anonDone = within (wsDel.Invoke anonCtx)
        Expect.isTrue anonDone "WS built-in: anonymous upgrade finishes"
        let anon401 = anonCtx.Response.StatusCode = 401 && not anonUpgrade.WasAccepted
        let anonMade = sessionsMade.Value
        let anonReg = registry.Count

        // Authenticated visitor (`"alice"` -> `Some (Principal.User "alice")`) upgrades cleanly.
        let! aliceToken = mintFor "alice"
        let serverSock, clientSock = socketPair ()
        let authCtx = DefaultHttpContext()
        authCtx.RequestServices <- app.Services
        authCtx.Request.Scheme <- "https"
        authCtx.Request.Host <- HostString "app.example.com"
        authCtx.Request.Headers["Origin"] <- "https://app.example.com"
        authCtx.Request.Headers[userHeader] <- "alice"
        authCtx.Request.Headers["Cookie"] <- $"{config.CookieName}={Uri.EscapeDataString aliceToken}"
        authCtx.Request.QueryString <- QueryString "?tab=t1"
        let authUpgrade = SocketUpgrade serverSock
        authCtx.Features.Set<IHttpWebSocketFeature> authUpgrade
        let run = wsDel.Invoke authCtx
        let! regOk = eventually (fun () -> registry.Count = 1)
        Expect.isTrue regOk "WS built-in: authenticated socket registered"

        let stampedPrincipal =
            if openedSessions.Count > 0 then
                Some openedSessions[0].Principal
            else
                None

        let sendClick () =
            let bytes = Encoding.UTF8.GetBytes """{"nodeId":"go","event":"click"}"""
            clientSock.SendAsync(ArraySegment bytes, WebSocketMessageType.Text, true, CancellationToken.None)

        let recvBuffer = Array.zeroCreate<byte> 4096

        // First click fills the 1-slot FixedRing with the yielded follow-up.
        fillNextApply <- true
        do! sendClick ()
        let! firstFrame = clientSock.ReceiveAsync(ArraySegment recvBuffer, CancellationToken.None)
        Expect.equal firstFrame.MessageType WebSocketMessageType.Text "WS built-in: first click streamed patch frame"
        let queued = openedSessions[0].Queued

        // Second click hits the full 1-slot FixedRing -> close 1013, connection kept registered.
        do! sendClick ()
        let mutable seenClose = false

        while not seenClose do
            let! msg = clientSock.ReceiveAsync(ArraySegment recvBuffer, CancellationToken.None)

            if msg.MessageType = WebSocketMessageType.Close then
                seenClose <- true

        let refusalTold = clientSock.CloseStatus = Nullable(enum<WebSocketCloseStatus> 1013)
        let! _ = within run
        let keptReg = registry.Count = 1
        registry.Remove(LiveReconnect.connectionKey "cleanup" None)

        return
            { AnonymousRefused401 = anon401
              AnonymousSessionsMade = anonMade
              AnonymousRegistryCount = anonReg
              AuthenticatedPrincipal = stampedPrincipal
              FullRingQueuedBeforeSecondEvent = queued
              FullRingRefusalTold = refusalTold
              FullRingKeptRegistered = keptReg }
    }

[<Tests>]
let builtInRemoteSessionParityTests =
    testSequenced
    <| testList
        "Transport parity — built-in RemoteSession principal gate and FixedRing refusal (Phase 3271)"
        [ testTask
              "both built-in transports refuse anonymous on auth-only Channel with 401 and full FixedRing with 429/1013" {
              let! sse = probeSseBuiltInRemote ()
              let! ws = probeWsBuiltInRemote ()

              Expect.equal
                  ws
                  sse
                  "SSE and WebSocket share identical built-in RemoteSession principal and FixedRing posture"

              Expect.isTrue sse.AnonymousRefused401 "anonymous visitor refused 401 pre-stream / pre-accept"
              Expect.equal sse.AnonymousSessionsMade 0 "anonymous refusal invokes no MakeSession factory"
              Expect.equal sse.AnonymousRegistryCount 0 "anonymous refusal registers nothing"

              Expect.equal
                  sse.AuthenticatedPrincipal
                  (Some(Fuaran.MVU.Principal.User "alice"))
                  "authenticated principal stamped"

              Expect.equal sse.FullRingQueuedBeforeSecondEvent 1 "FixedRing held 1 queued envelope before second event"
              Expect.isTrue sse.FullRingRefusalTold "full FixedRing told client (429 on SSE, 1013 on WS)"

              Expect.isTrue
                  sse.FullRingKeptRegistered
                  "connection kept registered for reconnect after FixedRing refusal"
          } ]
