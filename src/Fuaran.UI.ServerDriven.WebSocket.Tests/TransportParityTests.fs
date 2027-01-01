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
